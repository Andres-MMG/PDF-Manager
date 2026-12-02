using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

internal static class MsiSupport
{
    private const int ErrorInsufficientBuffer = 122;
    private const uint FileListDirectory = 0x0001;
    private const uint FileReadAttributes = 0x0080;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const string SystemSid = "S-1-5-18";
    private const string AdministratorsSid = "S-1-5-32-544";
    private const string LocalServiceSid = "S-1-5-19";

    private static readonly string[] BroadWriteSids =
    {
        "S-1-1-0",       // Everyone
        "S-1-5-7",       // Anonymous Logon
        "S-1-5-11",      // Authenticated Users
        "S-1-5-32-545",  // Users
        "S-1-5-32-546"   // Guests
    };

    private enum SidNameUse
    {
        User = 1
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupAccountSid(
        string systemName,
        byte[] sid,
        System.Text.StringBuilder name,
        ref uint nameLength,
        System.Text.StringBuilder domain,
        ref uint domainLength,
        out SidNameUse use);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetWindowsDirectory(
        System.Text.StringBuilder buffer,
        uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle file,
        out ByHandleFileInformation information);

    private static int Main(string[] args)
    {
        try
        {
            if (args == null || args.Length != 2)
            {
                return Fail("Uso: MsiSupport.exe provision <SID-operador> | tray <SID-operador>.");
            }

            SecurityIdentifier operatorSid = ParseInteractiveUserSid(args[1]);
            if (String.Equals(args[0], "provision", StringComparison.OrdinalIgnoreCase))
            {
                Provision(operatorSid);
                return 0;
            }

            if (String.Equals(args[0], "tray", StringComparison.OrdinalIgnoreCase))
            {
                RunTrayForCurrentUser(operatorSid);
                return 0;
            }

            return Fail("Modo no válido. Use provision o tray.");
        }
        catch (Exception exception)
        {
            return Fail("No se pudo preparar PDF Manager: " + exception.Message);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("MsiSupport: " + message);
        WriteInstallerDiagnostic(message);
        return 1;
    }

    private static void WriteInstallerDiagnostic(string message)
    {
        // The MSI installs this source before the deferred custom action. Never create a
        // source here: that would turn a diagnostic into an unexpected registry mutation.
        try
        {
            if (EventLog.SourceExists("PdfManager Service"))
            {
                EventLog.WriteEntry("PdfManager Service", message, EventLogEntryType.Error, 1001);
            }
        }
        catch
        {
            // The original custom-action failure remains the authoritative installer result.
        }
    }

    private static SecurityIdentifier ParseInteractiveUserSid(string value)
    {
        SecurityIdentifier sid;
        try
        {
            sid = new SecurityIdentifier(value);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("El SID del operador no tiene un formato válido.");
        }

        if (!sid.IsAccountSid() ||
            String.Equals(sid.Value, SystemSid, StringComparison.OrdinalIgnoreCase) ||
            String.Equals(sid.Value, LocalServiceSid, StringComparison.OrdinalIgnoreCase) ||
            sid.Value.StartsWith("S-1-5-32-", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("El SID indicado no corresponde a una cuenta de operador.");
        }

        SidNameUse use;
        LookupUserSid(sid, out use);
        if (use != SidNameUse.User)
        {
            throw new InvalidOperationException("El SID indicado debe identificar a un usuario, no a un grupo o servicio.");
        }

        return sid;
    }

    private static void LookupUserSid(SecurityIdentifier sid, out SidNameUse use)
    {
        byte[] sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);
        uint nameLength = 0;
        uint domainLength = 0;
        SidNameUse ignored;
        LookupAccountSid(null, sidBytes, null, ref nameLength, null, ref domainLength, out ignored);
        int error = Marshal.GetLastWin32Error();
        if (error != ErrorInsufficientBuffer || nameLength == 0)
        {
            throw new Win32Exception(error, "No se pudo validar el SID del operador.");
        }

        System.Text.StringBuilder name = new System.Text.StringBuilder((int)nameLength);
        System.Text.StringBuilder domain = new System.Text.StringBuilder((int)domainLength);
        if (!LookupAccountSid(null, sidBytes, name, ref nameLength, domain, ref domainLength, out use))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo resolver el SID del operador.");
        }
    }

    private static void Provision(SecurityIdentifier operatorSid)
    {
        string inbox = GetInboxPath();
        string state = Path.Combine(inbox, ".pdfmanager");
        string finalized = Path.Combine(inbox, "Finalizados");
        string processed = Path.Combine(inbox, "Procesados");
        string[] directories = { inbox, state, finalized, processed };

        ValidateProvisionTargets(directories, operatorSid);

        DirectorySecurity newInboxAcl = CreateInboxAcl(operatorSid);
        EnsureDirectory(inbox, newInboxAcl, operatorSid);
        using (SafeFileHandle inboxHandle = OpenPinnedDirectory(inbox))
        {
            EnsurePinnedDirectoryIsRegular(inboxHandle);
            AssertSafeExistingDirectory(inbox, operatorSid);
            AssertRequiredAccess(inbox, operatorSid);
            EnsureDirectory(state, CreateInboxAcl(operatorSid), operatorSid);
            EnsureDirectory(finalized, CreateInboxAcl(operatorSid), operatorSid);
            EnsureDirectory(processed, CreateInboxAcl(operatorSid), operatorSid);
        }
    }

    private static void ValidateProvisionTargets(string[] directories, SecurityIdentifier operatorSid)
    {
        string systemRoot = GetSystemDriveRoot();
        AssertRegularDirectory(systemRoot, "La unidad del sistema");

        int index;
        for (index = 0; index < directories.Length; index++)
        {
            string directory = directories[index];
            if (!IsDirectChildOrDescendant(directory, systemRoot))
            {
                throw new InvalidOperationException("La ruta del buzón no está dentro de la unidad del sistema.");
            }

            if (PathExistsAsFile(directory))
            {
                throw new InvalidOperationException("Existe un archivo donde se requiere una carpeta protegida: " + directory);
            }

            if (Directory.Exists(directory))
            {
                AssertSafeExistingDirectory(directory, operatorSid);
            }
        }
    }

    private static bool PathExistsAsFile(string path)
    {
        return File.Exists(path) && !Directory.Exists(path);
    }

    private static SafeFileHandle OpenPinnedDirectory(string path)
    {
        SafeFileHandle handle = CreateFile(
            path,
            FileListDirectory | FileReadAttributes,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle == null || handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (handle != null)
            {
                handle.Dispose();
            }
            throw new Win32Exception(error, "No se pudo bloquear la carpeta existente durante la preparación.");
        }

        return handle;
    }

    private static void EnsurePinnedDirectoryIsRegular(SafeFileHandle handle)
    {
        ByHandleFileInformation information;
        if (!GetFileInformationByHandle(handle, out information))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo comprobar la carpeta protegida.");
        }

        if ((information.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("La carpeta protegida no puede ser un enlace o punto de montaje.");
        }
    }

    private static bool IsDirectChildOrDescendant(string candidate, string parent)
    {
        string normalizedCandidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return normalizedCandidate.StartsWith(normalizedParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureDirectory(
        string path,
        DirectorySecurity securityForNewDirectory,
        SecurityIdentifier operatorSid)
    {
        if (!Directory.Exists(path))
        {
            if (securityForNewDirectory == null)
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                Directory.CreateDirectory(path, securityForNewDirectory);
            }
        }

        AssertSafeExistingDirectory(path, operatorSid);
        AssertRequiredAccess(path, operatorSid);
    }

    private static void AssertSafeExistingDirectory(string path, SecurityIdentifier operatorSid)
    {
        AssertRegularDirectory(path, "La carpeta protegida");
        DirectorySecurity security = Directory.GetAccessControl(path, AccessControlSections.Access | AccessControlSections.Owner);
        SecurityIdentifier owner = (SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier));
        if (!String.Equals(owner.Value, SystemSid, StringComparison.OrdinalIgnoreCase) &&
            !String.Equals(owner.Value, AdministratorsSid, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("La carpeta existente no tiene un propietario administrativo confiable: " + path);
        }

        AuthorizationRuleCollection rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
        foreach (FileSystemAccessRule rule in rules)
        {
            SecurityIdentifier identity = rule.IdentityReference as SecurityIdentifier;
            if (identity != null &&
                rule.AccessControlType == AccessControlType.Allow &&
                IsBroadWriteIdentity(identity) &&
                GrantsWrite(rule.FileSystemRights))
            {
                throw new InvalidOperationException("La carpeta existente concede escritura amplia y no se puede reutilizar: " + path);
            }
        }
    }

    private static void AssertRegularDirectory(string path, string description)
    {
        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException(description + " no existe: " + path);
        }

        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(description + " debe ser una carpeta normal y no un enlace o punto de montaje.");
        }
    }

    private static bool IsBroadWriteIdentity(SecurityIdentifier sid)
    {
        int index;
        for (index = 0; index < BroadWriteSids.Length; index++)
        {
            if (String.Equals(sid.Value, BroadWriteSids[index], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool GrantsWrite(FileSystemRights rights)
    {
        FileSystemRights writeRights =
            FileSystemRights.WriteData |
            FileSystemRights.AppendData |
            FileSystemRights.WriteAttributes |
            FileSystemRights.WriteExtendedAttributes |
            FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions |
            FileSystemRights.TakeOwnership;
        return (rights & writeRights) != 0;
    }

    private static DirectorySecurity CreateInboxAcl(SecurityIdentifier operatorSid)
    {
        DirectorySecurity security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        AddRule(security, new SecurityIdentifier(SystemSid), FileSystemRights.FullControl, true);
        AddRule(security, new SecurityIdentifier(AdministratorsSid), FileSystemRights.FullControl, true);
        AddRule(security, new SecurityIdentifier(LocalServiceSid), FileSystemRights.Modify, true);
        AddRule(security, operatorSid, FileSystemRights.Modify, true);
        return security;
    }

    private static void AssertRequiredAccess(string path, SecurityIdentifier operatorSid)
    {
        DirectorySecurity security = Directory.GetAccessControl(path, AccessControlSections.Access);
        AssertRequiredAccessRule(security, new SecurityIdentifier(LocalServiceSid), path);
        AssertRequiredAccessRule(security, operatorSid, path);
    }

    private static void AssertRequiredAccessRule(DirectorySecurity security, SecurityIdentifier identity, string path)
    {
        AuthorizationRuleCollection rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
        bool grantsModify = false;
        foreach (FileSystemAccessRule rule in rules)
        {
            SecurityIdentifier existingIdentity = rule.IdentityReference as SecurityIdentifier;
            if (existingIdentity != null &&
                String.Equals(existingIdentity.Value, identity.Value, StringComparison.OrdinalIgnoreCase))
            {
                if (rule.AccessControlType == AccessControlType.Deny && GrantsWrite(rule.FileSystemRights))
                {
                    throw new InvalidOperationException("La carpeta existente niega acceso requerido a PDF Manager: " + path);
                }

                if (rule.AccessControlType == AccessControlType.Allow &&
                    (rule.FileSystemRights & FileSystemRights.Modify) == FileSystemRights.Modify)
                {
                    grantsModify = true;
                }
            }
        }

        if (!grantsModify)
        {
            throw new InvalidOperationException("La carpeta existente no concede Modificar a la cuenta requerida de PDF Manager: " + path);
        }
    }

    private static void AddRule(DirectorySecurity security, SecurityIdentifier identity, FileSystemRights rights, bool inherit)
    {
        InheritanceFlags inheritance = inherit
            ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit
            : InheritanceFlags.None;
        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            rights,
            inheritance,
            PropagationFlags.None,
            AccessControlType.Allow));
    }

    private static void RunTrayForCurrentUser(SecurityIdentifier operatorSid)
    {
        WindowsIdentity current = WindowsIdentity.GetCurrent();
        if (current == null || current.User == null || !String.Equals(current.User.Value, operatorSid.Value, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string baseDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        AssertRegularDirectory(baseDirectory, "La carpeta instalada de PDF Manager");
        string desktopDirectory = Path.Combine(baseDirectory, "desktop");
        AssertRegularDirectory(desktopDirectory, "La carpeta del editor instalado");
        string executable = Path.Combine(desktopDirectory, "PdfManager.Desktop.exe");
        executable = Path.GetFullPath(executable);
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("No se encontró el editor instalado de PDF Manager.", executable);
        }
        if ((File.GetAttributes(executable) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("El editor instalado no puede ser un enlace o punto de montaje.");
        }

        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = executable;
        startInfo.Arguments = "--tray --inbox \"" + GetInboxPath() + "\"";
        startInfo.WorkingDirectory = Path.GetDirectoryName(executable);
        startInfo.UseShellExecute = false;
        Process.Start(startInfo);
    }

    private static string GetInboxPath()
    {
        return Path.Combine(GetSystemDriveRoot(), "EscanerPDF");
    }

    private static string GetSystemDriveRoot()
    {
        System.Text.StringBuilder windowsDirectory = new System.Text.StringBuilder(32768);
        uint length = GetWindowsDirectory(windowsDirectory, (uint)windowsDirectory.Capacity);
        if (length == 0 || length >= windowsDirectory.Capacity)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo determinar la unidad de Windows.");
        }

        string root = Path.GetPathRoot(windowsDirectory.ToString());
        if (String.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
        {
            throw new InvalidOperationException("Windows no informó una unidad de sistema válida.");
        }

        return root;
    }
}
