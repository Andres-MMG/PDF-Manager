using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

[assembly: InternalsVisibleTo("PdfManager.Tests")]

namespace PdfManager.Core;

public sealed class ScannerFolderSettings
{
    private const string MachineKey = @"SOFTWARE\Myl\PDF Manager";
    private const string MachineValue = "ScannerInbox";
    private readonly string? initialInbox;
    private readonly string? trialSettingsFile;
    public bool IsMachineWide { get; }

    private ScannerFolderSettings(string? initialInbox, string? trialSettingsFile, bool isMachineWide)
    {
        this.initialInbox = initialInbox;
        this.trialSettingsFile = trialSettingsFile;
        IsMachineWide = isMachineWide;
    }

    public static ScannerFolderSettings FromArguments(string[] args, bool windowsService = false)
    {
        int index = Array.FindIndex(args, arg => arg.Equals("--inbox", StringComparison.OrdinalIgnoreCase));
        string? inbox = index < 0 ? null : index + 1 < args.Length ? new ScanWorkspace(args[index + 1]).Inbox
            : throw new ArgumentException("Falta la carpeta después de --inbox.");
        if (args.Contains("--installed", StringComparer.OrdinalIgnoreCase))
        {
            string drive = Path.GetPathRoot(Environment.SystemDirectory) ?? throw new IOException("No se pudo identificar la unidad de Windows.");
            inbox ??= Path.Combine(drive, "EscanerPDF");
            return new(inbox, null, true);
        }
        if (windowsService || inbox is null) return new(inbox, null, true);
        if (OperatingSystem.IsWindows() && IsLegacyInstalledShortcut(inbox)) return new(inbox, null, true);
        if (OperatingSystem.IsWindows() && IsPrivileged())
            return new(inbox, null, false); // Elevated CLI jobs must not consume a user's override.
        return ForTrial(inbox, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PdfManager", "Perfiles"));
    }

    public static ScannerFolderSettings ForTrial(string initialFolder, string userSettingsDirectory)
    {
        string folder = new ScanWorkspace(initialFolder).Inbox;
        if (!Path.IsPathFullyQualified(userSettingsDirectory))
            throw new ArgumentException("No se pudo identificar la carpeta de configuración del usuario.");
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())));
        return new(folder, Path.Combine(userSettingsDirectory, id + ".json"), false);
    }

    public ScanWorkspace Read(bool forMonitoring = false)
    {
        if (IsMachineWide && OperatingSystem.IsWindows())
        {
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = registry.OpenSubKey(MachineKey);
            if (key?.GetValue(MachineValue) is { } value)
            {
                if (value is not string[] { Length: 2 } selection)
                    throw new InvalidOperationException("La configuración del servicio no contiene una carpeta y un operador válidos.");
                // An installation transferred to another operator starts in its own provisioned inbox.
                if (key.GetValue("OperatorSid") is not string installedOperator || installedOperator == selection[1])
                {
                    var workspace = new ScanWorkspace(selection[0]);
                    if (forMonitoring)
                    {
                        ValidateSelectedFolder(workspace);
                        ValidateMachineLocation(workspace);
                        ValidateMachineAccess(workspace, new SecurityIdentifier(selection[1]));
                    }
                    return workspace;
                }
            }
        }
        if (trialSettingsFile is not null && File.Exists(trialSettingsFile)) return ReadFile(trialSettingsFile);
        if (initialInbox is not null) return new ScanWorkspace(initialInbox);
        string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PdfManager", "settings.json");
        if (!File.Exists(legacy))
        {
            if (OperatingSystem.IsWindows() && InstalledRoot() is not null)
                return new ScanWorkspace(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "EscanerPDF"));
            throw new IOException("Instale PDF Manager o indique la carpeta de escaneo con --inbox.");
        }
        return ReadFile(legacy);
    }

    private static ScanWorkspace ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var json = JsonDocument.Parse(file);
        return new ScanWorkspace(json.RootElement.GetProperty("Inbox").GetString() ?? "");
    }

    public async Task<ScanWorkspace> ChangeAsync(string newFolder)
    {
        var workspace = new ScanWorkspace(newFolder);
        var previous = Read();
        if (previous.Inbox.Equals(workspace.Inbox, StringComparison.OrdinalIgnoreCase)) return workspace;
        if (Directory.Exists(previous.State) && Directory.EnumerateFiles(previous.State, "publication-*.json").Any())
            throw new InvalidOperationException("Espere a que finalice la publicación pendiente antes de cambiar de carpeta.");
        ValidateSelectedFolder(workspace);
        if (!IsMachineWide)
        {
            if (trialSettingsFile is null)
                throw new InvalidOperationException("Abra la prueba con su cuenta de usuario sin elevar para cambiar la carpeta.");
            workspace.EnsureDirectories();
            Directory.CreateDirectory(Path.GetDirectoryName(trialSettingsFile)!);
            string temporary = trialSettingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(new { workspace.Inbox }));
                File.Move(temporary, trialSettingsFile, overwrite: true);
            }
            finally { File.Delete(temporary); }
            return workspace;
        }
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        await ChangeMachineFolderAsync(workspace);
        return workspace;
    }

    private static void ValidateSelectedFolder(ScanWorkspace workspace)
    {
        string path = workspace.Inbox;
        if (!Directory.Exists(path)) throw new InvalidOperationException("Seleccione una carpeta de escaneo que ya exista.");
        if (OperatingSystem.IsWindows() && (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Fixed))
            throw new ArgumentException("Elija una carpeta en un disco local fijo.");
        foreach (var parent in EnumerateParents(path))
        {
            if (parent.Name.Equals(".pdfmanager", StringComparison.OrdinalIgnoreCase) ||
                parent.Name.Equals("Finalizados", StringComparison.OrdinalIgnoreCase) ||
                parent.Name.Equals("Procesados", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Elija la carpeta de entrada, fuera de las carpetas de estado, finalizados y procesados.");
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("La carpeta de entrada y sus carpetas superiores deben ser carpetas locales sin enlaces.");
        }
        foreach (var directory in new[] { workspace.State, workspace.Output, workspace.Processed })
            if (Path.Exists(directory) && (File.GetAttributes(directory) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new InvalidOperationException("Una de las carpetas de trabajo es un enlace o un archivo.");
    }

    private static IEnumerable<DirectoryInfo> EnumerateParents(string path)
    {
        for (DirectoryInfo? entry = new(path); entry is not null; entry = entry.Parent) yield return entry;
    }

    [SupportedOSPlatform("windows")]
    private static bool IsLegacyInstalledShortcut(string inbox)
    {
        string defaultInbox = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "EscanerPDF");
        return inbox.Equals(defaultInbox, StringComparison.OrdinalIgnoreCase) && InstalledRoot() is not null;
    }

    [SupportedOSPlatform("windows")]
    private static string? InstalledRoot()
    {
        var bin = new DirectoryInfo(AppContext.BaseDirectory);
        var root = bin.Parent;
        if (root is null || !(bin.Name.Equals("desktop", StringComparison.OrdinalIgnoreCase) || bin.Name.Equals("service", StringComparison.OrdinalIgnoreCase))) return null;
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new[] { "PDF Manager", "PdfManager" }.Any(name => Path.Combine(programFiles, name).Equals(root.FullName, StringComparison.OrdinalIgnoreCase)) ? root.FullName : null;
    }

    [SupportedOSPlatform("windows")]
    private static bool IsPrivileged()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return !Environment.UserInteractive || identity.IsSystem ||
               identity.User?.IsWellKnown(WellKnownSidType.LocalServiceSid) == true ||
               identity.User?.IsWellKnown(WellKnownSidType.NetworkServiceSid) == true ||
               new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [SupportedOSPlatform("windows")]
    private static async Task ChangeMachineFolderAsync(ScanWorkspace workspace)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var operatorSid = identity.User ?? throw new UnauthorizedAccessException("No se pudo identificar al operador.");
        ValidateMachineLocation(workspace);
        ValidateInstalledOperator(operatorSid);
        await PrepareAndCommitMachineFolderAsync(workspace, operatorSid, () =>
        {
            ValidateFolderAccess(workspace, operatorSid);
            return PersistMachineFolderAsync(workspace, operatorSid);
        });
    }

    [SupportedOSPlatform("windows")]
    internal static async Task PrepareAndCommitMachineFolderAsync(ScanWorkspace workspace, SecurityIdentifier operatorSid, Func<Task> commit)
    {
        var serviceSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        var root = new DirectoryInfo(workspace.Inbox);
        string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PdfManager", "Perfiles");
        Directory.CreateDirectory(profile);
        // Serialize edits by the installed operator, including the time spent waiting for UAC.
        using var changeLock = new FileStream(Path.Combine(profile, "folder-settings.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var acl = root.GetAccessControl();
        FileSystemAccessRule[]? previous = null;
        FileSystemAccessRule[]? applied = null;
        if (!HasModify(acl, serviceSid))
        {
            // Limit a permission grant to a private, operator-owned scanner folder; never elevate it.
            if (IsPrivileged() || !operatorSid.Equals(acl.GetOwner(typeof(SecurityIdentifier))) ||
                root.EnumerateFileSystemInfos().Any(item => (item.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    ((item.Attributes & FileAttributes.Directory) != 0
                        ? !new[] { ".pdfmanager", "Finalizados", "Procesados" }.Contains(item.Name, StringComparer.OrdinalIgnoreCase)
                        : !item.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Elija una carpeta dedicada al escáner con permiso Modificar para el operador y SERVICIO LOCAL.");
            EnsurePrivateAcl(acl);
            previous = ExplicitServiceRules(acl, serviceSid);
            acl.AddAccessRule(new FileSystemAccessRule(serviceSid, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            applied = ExplicitServiceRules(acl, serviceSid);
            root.SetAccessControl(acl);
        }
        try
        {
            workspace.EnsureDirectories();
            await commit();
        }
        catch
        {
            if (previous is not null && applied is not null)
            {
                // Re-read the current ACL so unrelated edits made while UAC was open survive.
                var current = root.GetAccessControl();
                var currentRules = ExplicitServiceRules(current, serviceSid);
                if (currentRules.Select(rule => rule.FileSystemRights).SequenceEqual(applied.Select(rule => rule.FileSystemRights)))
                {
                    foreach (var rule in currentRules) current.RemoveAccessRuleSpecific(rule);
                    foreach (var rule in previous) current.AddAccessRule(rule);
                    root.SetAccessControl(current);
                }
            }
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule[] ExplicitServiceRules(DirectorySecurity acl, SecurityIdentifier serviceSid) =>
        acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>()
            .Where(rule => rule.IdentityReference.Equals(serviceSid) && rule.AccessControlType == AccessControlType.Allow &&
                           rule.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) &&
                           rule.PropagationFlags == PropagationFlags.None)
            .OrderBy(rule => rule.FileSystemRights).ToArray();

    [SupportedOSPlatform("windows")]
    private static async Task PersistMachineFolderAsync(ScanWorkspace workspace, SecurityIdentifier operatorSid)
    {
        try { WriteMachineValue(workspace.Inbox, operatorSid); return; }
        catch (UnauthorizedAccessException) { /* Only the registry write requires elevation. */ }
        catch (System.Security.SecurityException) { }

        string installedRoot = InstalledRoot() ?? throw new InvalidOperationException("Abra el editor instalado desde el menú Inicio para configurar el servicio.");
        string installed = Path.Combine(installedRoot, "service", "PdfManager.Service.exe");
        if (!File.Exists(installed) || File.GetAttributes(installed).HasFlag(FileAttributes.ReparsePoint) ||
            EnumerateParents(Path.GetDirectoryName(installed)!).Any(directory => directory.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidOperationException("Instale la versión actual de PDF Manager para cambiar la carpeta del servicio.");
        var start = new ProcessStartInfo(installed) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        start.ArgumentList.Add("--set-machine-inbox");
        start.ArgumentList.Add(workspace.Inbox);
        start.ArgumentList.Add(operatorSid.Value);
        try
        {
            using var helper = Process.Start(start) ?? throw new IOException("No se pudo abrir la configuración del servicio.");
            await helper.WaitForExitAsync();
            if (helper.ExitCode != 0) throw new InvalidOperationException("No se pudo guardar la carpeta del servicio. Compruebe los permisos de la carpeta seleccionada.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Windows canceló el cambio de la carpeta del servicio. Se conserva la carpeta anterior.", ex);
        }
    }

    // The installed helper validates access without creating directories or altering their permissions.
    [SupportedOSPlatform("windows")]
    public static void SetMachineInbox(string path, string operatorSid)
    {
        var workspace = new ScanWorkspace(path);
        ValidateSelectedFolder(workspace);
        ValidateMachineLocation(workspace);
        var sid = new SecurityIdentifier(operatorSid);
        ValidateMachineAccess(workspace, sid);
        WriteMachineValue(workspace.Inbox, sid);
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateMachineLocation(ScanWorkspace workspace)
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
                     Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData })
        {
            string system = Environment.GetFolderPath(folder);
            if (system.Length != 0 && (workspace.Inbox.Equals(system, StringComparison.OrdinalIgnoreCase) ||
                workspace.Inbox.StartsWith(system + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Elija una carpeta de escaneo fuera de las carpetas del sistema y de los programas.");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateMachineAccess(ScanWorkspace workspace, SecurityIdentifier operatorSid)
    {
        ValidateInstalledOperator(operatorSid);
        ValidateFolderAccess(workspace, operatorSid);
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateInstalledOperator(SecurityIdentifier operatorSid)
    {
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = registry.OpenSubKey(MachineKey);
        if (key?.GetValue("OperatorSid") is string installedOperator && installedOperator != operatorSid.Value)
            throw new InvalidOperationException("Solo el operador configurado para PDF Manager puede cambiar la carpeta del escáner.");
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateFolderAccess(ScanWorkspace workspace, SecurityIdentifier operatorSid)
    {
        var serviceSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        foreach (string path in new[] { workspace.Inbox, workspace.State, workspace.Output, workspace.Processed })
        {
            var directory = new DirectoryInfo(path);
            if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("La carpeta de entrada y las carpetas de trabajo deben existir y no pueden ser enlaces.");
            var acl = directory.GetAccessControl();
            var owner = (SecurityIdentifier?)acl.GetOwner(typeof(SecurityIdentifier));
            if (owner != operatorSid && owner?.Value is not ("S-1-5-18" or "S-1-5-32-544"))
                throw new InvalidOperationException("La carpeta de escaneo debe pertenecer al operador, a los administradores o al sistema.");
            if (!HasModify(acl, operatorSid) || !HasModify(acl, serviceSid))
                throw new InvalidOperationException("El operador y SERVICIO LOCAL necesitan permiso Modificar en la carpeta seleccionada y sus carpetas de trabajo.");
            EnsurePrivateAcl(acl);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool HasModify(DirectorySecurity acl, SecurityIdentifier identity)
    {
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>()
            .Where(r => !r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)).ToArray();
        return !rules.Any(r => r.AccessControlType == AccessControlType.Deny && (r.FileSystemRights & FileSystemRights.Modify) != 0) &&
               rules.Any(r => r.IdentityReference.Equals(identity) && r.AccessControlType == AccessControlType.Allow &&
                              r.FileSystemRights.HasFlag(FileSystemRights.Modify));
    }

    [SupportedOSPlatform("windows")]
    private static void EnsurePrivateAcl(DirectorySecurity acl)
    {
        var writes = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete |
                     FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership |
                     FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes;
        foreach (var rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>())
            if (rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & writes) != 0 &&
                rule.IdentityReference.Value is "S-1-1-0" or "S-1-5-7" or "S-1-5-11" or "S-1-5-32-545" or "S-1-5-32-546")
                throw new InvalidOperationException("Elija una carpeta privada para las fichas. Esta carpeta permite escritura general.");
    }

    [SupportedOSPlatform("windows")]
    private static void WriteMachineValue(string path, SecurityIdentifier operatorSid)
    {
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = registry.CreateSubKey(MachineKey, writable: true);
        key.SetValue(MachineValue, new[] { path, operatorSid.Value }, RegistryValueKind.MultiString);
    }
}
