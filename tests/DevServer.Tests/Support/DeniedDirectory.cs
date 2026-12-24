using System.Security.AccessControl;
using System.Security.Principal;

namespace DevServer.Tests.Support;

/// <summary>A folder the account running the tests may not list, until this is disposed.</summary>
internal sealed class DeniedDirectory : IDisposable
{
    private readonly DirectoryInfo _directory;
    private readonly FileSystemAccessRule _rule;

    public DeniedDirectory(string path)
    {
        _directory = new DirectoryInfo(path);

        _rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!,
            FileSystemRights.ListDirectory | FileSystemRights.ReadData,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny);

        var security = _directory.GetAccessControl();
        security.AddAccessRule(_rule);
        _directory.SetAccessControl(security);
    }

    public void Dispose()
    {
        var security = _directory.GetAccessControl();
        security.RemoveAccessRule(_rule);
        _directory.SetAccessControl(security);
    }
}
