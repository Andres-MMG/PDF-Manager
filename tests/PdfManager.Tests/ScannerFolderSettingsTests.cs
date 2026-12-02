using PdfManager.Core;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PdfManager.Tests;

public sealed class ScannerFolderSettingsTests
{
    [Fact]
    public async Task NewSelectionIsSharedByTheTwoProcessesAndRetainsTheOldInputs()
    {
        using var root = new TestFolder();
        string original = Directory.CreateDirectory(Path.Combine(root.Path, "first")).FullName;
        string next = Directory.CreateDirectory(Path.Combine(root.Path, "second")).FullName;
        string profile = Path.Combine(root.Path, "profile");
        var editor = ScannerFolderSettings.ForTrial(original, profile);
        var service = ScannerFolderSettings.ForTrial(original, profile);
        File.WriteAllText(Path.Combine(original, "pending.pdf"), "existing input");
        Assert.Equal(original, service.Read().Inbox);
        Assert.Equal(next, (await editor.ChangeAsync(next)).Inbox);
        Assert.Equal(next, service.Read().Inbox);
        Assert.Equal(next, ScannerFolderSettings.ForTrial(original, profile).Read().Inbox);
        Assert.True(File.Exists(Path.Combine(original, "pending.pdf")));
        Assert.True(Directory.Exists(Path.Combine(next, ".pdfmanager")));
        Assert.Equal(original, (await editor.ChangeAsync(original)).Inbox);
        Assert.Equal(original, service.Read().Inbox);
    }

    [Fact]
    public async Task InvalidSelectionRetainsLastChoiceAndOtherProfilesAreIndependent()
    {
        using var root = new TestFolder();
        string original = Directory.CreateDirectory(Path.Combine(root.Path, "first")).FullName;
        string next = Directory.CreateDirectory(Path.Combine(root.Path, "second")).FullName;
        string profile = Path.Combine(root.Path, "profile");
        var settings = ScannerFolderSettings.ForTrial(original, profile);
        await settings.ChangeAsync(next);
        await Assert.ThrowsAsync<ArgumentException>(() => settings.ChangeAsync("relative"));
        await Assert.ThrowsAsync<ArgumentException>(() => settings.ChangeAsync(Path.Combine(next, "Procesados")));
        string missing = Path.Combine(root.Path, "missing");
        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.ChangeAsync(missing));
        Assert.False(Directory.Exists(missing));
        Assert.Equal(next, settings.Read().Inbox);
        Assert.Equal(original, ScannerFolderSettings.ForTrial(original, Path.Combine(root.Path, "other-user")).Read().Inbox);
    }

    [Fact]
    public async Task UnfinishedPublicationRetainsItsFolderUntilRecoveryFinishes()
    {
        using var root = new TestFolder();
        var original = new ScanWorkspace(Path.Combine(root.Path, "first"));
        original.EnsureDirectories();
        string next = Directory.CreateDirectory(Path.Combine(root.Path, "second")).FullName;
        var settings = ScannerFolderSettings.ForTrial(original.Inbox, Path.Combine(root.Path, "profile"));
        string journal = Path.Combine(original.State, "publication-pending.json");
        File.WriteAllText(journal, "pending");
        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.ChangeAsync(next));
        Assert.Equal(original.Inbox, settings.Read().Inbox);
        Assert.Equal("pending", File.ReadAllText(journal));
    }

    [Fact]
    public void MachineHelperRefusesUnprovisionedDestinationWithoutCreatingAnything()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TestFolder();
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        string sid = identity.User!.Value;
        Assert.Throws<InvalidOperationException>(() =>
        {
            if (OperatingSystem.IsWindows()) ScannerFolderSettings.SetMachineInbox(root.Path, sid);
        });
        Assert.Empty(Directory.GetFileSystemEntries(root.Path));
    }

    [Fact]
    public async Task RejectedMachineChangeRestoresServiceRightsAndPreservesOtherAclEdits()
    {
        if (!OperatingSystem.IsWindows()) return;
        await VerifyCancelledChangeAsync();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task VerifyCancelledChangeAsync()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var root = new TestFolder();
        var directory = new DirectoryInfo(root.Path);
        var operatorSid = identity.User!;
        var serviceSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        var otherSid = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);
        var flags = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var initial = new DirectorySecurity();
        initial.SetAccessRuleProtection(true, false);
        initial.AddAccessRule(new FileSystemAccessRule(operatorSid, FileSystemRights.FullControl, flags, PropagationFlags.None, AccessControlType.Allow));
        initial.AddAccessRule(new FileSystemAccessRule(serviceSid, FileSystemRights.Read, flags, PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(initial);
        var workspace = new ScanWorkspace(root.Path);
        var cancelled = false;
        try
        {
            await ScannerFolderSettings.PrepareAndCommitMachineFolderAsync(workspace, operatorSid, () =>
            {
                if (OperatingSystem.IsWindows())
                {
                    var otherEdit = directory.GetAccessControl();
                    otherEdit.AddAccessRule(new FileSystemAccessRule(otherSid, FileSystemRights.Read, AccessControlType.Allow));
                    directory.SetAccessControl(otherEdit);
                }
                throw new OperationCanceledException();
            });
        }
        catch (OperationCanceledException) { cancelled = true; }
        Assert.True(cancelled);
        var rules = directory.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>().ToArray();
        var service = Assert.Single(rules, rule => rule.IdentityReference.Equals(serviceSid));
        Assert.False(service.FileSystemRights.HasFlag(FileSystemRights.Modify));
        Assert.True(service.FileSystemRights.HasFlag(FileSystemRights.Read));
        Assert.Contains(rules, rule => rule.IdentityReference.Equals(otherSid));
        foreach (string child in new[] { workspace.State, workspace.Output, workspace.Processed })
        {
            var childRules = new DirectoryInfo(child).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>();
            Assert.DoesNotContain(childRules, rule => rule.IdentityReference.Equals(serviceSid) && rule.FileSystemRights.HasFlag(FileSystemRights.Modify));
        }
    }
}
