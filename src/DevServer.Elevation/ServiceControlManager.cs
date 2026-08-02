using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DevServer.Elevation;

/// <summary>
/// The Service Control Manager, reached directly.
/// </summary>
/// <remarks>
/// <para>
/// <b>Interop rather than <c>sc.exe</c>, and the reason is the same one the verbs exist
/// for.</b> Shelling out would mean composing a command line inside an elevated process and
/// handing it to a shell to re-split — the one shape this helper is built to avoid. These
/// calls take typed arguments and return a code.
/// </para>
/// <para>
/// It creates entries; it never runs anything. The image path handed to
/// <see cref="Create"/> is stored for Windows to launch later, and nothing in this file
/// starts a process (`14` CR-13 revision 2).
/// </para>
/// </remarks>
internal static class ServiceControlManager
{
    private const string Advapi = "advapi32.dll";

    // Access masks, from the Windows service API. Named rather than inlined because a wrong
    // constant here fails as "access denied" — the least informative error the platform has.
    private const uint ScManagerConnect = 0x0001;
    private const uint ScManagerCreateService = 0x0002;

    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceEnumerateDependents = 0x0008;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceInterrogate = 0x0080;
    private const uint Delete = 0x00010000;
    private const uint ReadControl = 0x00020000;
    private const uint WriteDac = 0x00040000;

    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceErrorNormal = 0x00000001;

    private const uint StartTypeAutomatic = 0x00000002;
    private const uint StartTypeManual = 0x00000003;
    private const uint StartTypeDisabled = 0x00000004;

    private const uint DaclSecurityInformation = 0x00000004;

    private const int ErrorServiceExists = 1073;
    private const int ErrorInsufficientBuffer = 122;

    /// <summary>
    /// What the account that asked for the registration is granted over the service.
    /// </summary>
    /// <remarks>
    /// Read, start, stop and interrogate — and nothing that could reconfigure or delete it.
    /// Without this the user could register a service and then be refused permission to start
    /// it, because the Service Control Manager's default grants control to administrators
    /// only; with more than this, an unelevated process could re-aim a service at another
    /// executable, which is the whole reason registration is an elevated verb.
    /// </remarks>
    private const int ControllerRights =
        (int)(ServiceQueryConfig | ServiceQueryStatus | ServiceEnumerateDependents |
              ServiceStart | ServiceStop | ServiceInterrogate | ReadControl);

    /// <summary>Creates the service entry, or says why it could not.</summary>
    /// <param name="name">The derived service name. Checked by the caller against its prefix.</param>
    /// <param name="displayName">What the Services applet shows.</param>
    /// <param name="startType">One of the three the caller accepts.</param>
    /// <param name="account">The built-in account name, as Windows spells it.</param>
    /// <param name="imagePath">The whole command line, already quoted by the caller.</param>
    /// <param name="controllerSid">The account to grant start and stop to, or null for none.</param>
    /// <returns><see cref="Program.Ok"/>, or the exit code describing the failure.</returns>
    internal static int Create(
        string name,
        string displayName,
        uint startType,
        string account,
        string imagePath,
        string? controllerSid)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect | ScManagerCreateService);

        if (manager == IntPtr.Zero)
        {
            return Program.NotWritable;
        }

        try
        {
            var service = CreateService(
                manager,
                name,
                displayName,
                Delete | ReadControl | WriteDac | ServiceQueryConfig,
                ServiceWin32OwnProcess,
                startType,
                ServiceErrorNormal,
                imagePath,
                loadOrderGroup: null,
                tagId: IntPtr.Zero,
                dependencies: null,
                serviceStartName: account,
                password: null);

            if (service == IntPtr.Zero)
            {
                return Marshal.GetLastWin32Error() == ErrorServiceExists
                    ? Program.ServiceAlreadyRegistered
                    : Program.ServiceOperationFailed;
            }

            try
            {
                // A registration whose access control could not be written is undone rather
                // than left. A service the user cannot start is not a partial success — it is
                // an entry they did not ask for and cannot use, which is exactly what CR-3(b)
                // says must not survive the operation that created it.
                return controllerSid is null || Grant(service, controllerSid)
                    ? Program.Ok
                    : Undo(service, name);
            }
            finally
            {
                _ = CloseServiceHandle(service);
            }
        }
        finally
        {
            _ = CloseServiceHandle(manager);
        }
    }

    /// <summary>Removes the service entry. Absent is success.</summary>
    internal static int Delete_(string name)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);

        if (manager == IntPtr.Zero)
        {
            return Program.NotWritable;
        }

        try
        {
            var service = OpenService(manager, name, Delete);

            if (service == IntPtr.Zero)
            {
                // Absent is the requested state. Reporting a failure here would have a second
                // removal of an already-removed Package look like a defect.
                return Program.Ok;
            }

            try
            {
                return DeleteService(service) ? Program.Ok : Program.ServiceOperationFailed;
            }
            finally
            {
                _ = CloseServiceHandle(service);
            }
        }
        finally
        {
            _ = CloseServiceHandle(manager);
        }
    }

    /// <summary>The start type Windows stores, for one of the three words the caller accepts.</summary>
    /// <remarks>
    /// Boot-time and system-time start are absent because they are for kernel drivers loaded
    /// before the Service Control Manager exists. Offering them would let a caller ask for
    /// something Windows will not honor for a user-mode image.
    /// </remarks>
    internal static bool TryStartType(string declared, out uint startType)
    {
        switch (declared)
        {
            case "manual":
                startType = StartTypeManual;
                return true;

            case "automatic":
                startType = StartTypeAutomatic;
                return true;

            case "disabled":
                startType = StartTypeDisabled;
                return true;

            default:
                startType = StartTypeManual;
                return false;
        }
    }

    /// <summary>
    /// Puts back what a half-finished registration created.
    /// </summary>
    /// <remarks>
    /// Rule 13, inside the elevated process rather than left to the caller. The caller cannot
    /// do it: deleting a service is itself privileged, and by the time it learned of the
    /// failure this process would have exited and its privilege with it.
    /// </remarks>
    private static int Undo(IntPtr service, string name)
    {
        if (!DeleteService(service))
        {
            // The entry exists, the user cannot control it, and this process could not take
            // it back. Reported distinctly because the caller's advice differs: this is the
            // stranded entry CR-3(a) describes, and it needs a name to look for.
            return Program.ServiceStrandedEntry;
        }

        _ = name;
        return Program.ServiceOperationFailed;
    }

    /// <summary>Grants one account the right to start, stop and query the service.</summary>
    /// <remarks>
    /// The existing descriptor is read and added to rather than replaced. Writing a fresh one
    /// would drop the access control Windows established when the service was created, which
    /// is how a service ends up either unmanageable by administrators or open to everyone.
    /// </remarks>
    private static bool Grant(IntPtr service, string controllerSid)
    {
        SecurityIdentifier identifier;

        try
        {
            identifier = new SecurityIdentifier(controllerSid);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (!TryReadSecurity(service, out var existing))
        {
            return false;
        }

        var descriptor = new RawSecurityDescriptor(existing, 0);
        var acl = descriptor.DiscretionaryAcl;

        if (acl is null)
        {
            return false;
        }

        acl.InsertAce(
            0,
            new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, ControllerRights, identifier, false, null));

        descriptor.DiscretionaryAcl = acl;

        var written = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(written, 0);

        return SetServiceObjectSecurity(service, DaclSecurityInformation, written);
    }

    /// <summary>Reads the service's current security descriptor.</summary>
    /// <remarks>
    /// Two calls, because the Windows API answers the size question with a failure. The first
    /// is expected to fail with an insufficient buffer and is not an error.
    /// </remarks>
    private static bool TryReadSecurity(IntPtr service, out byte[] descriptor)
    {
        descriptor = [];

        if (QueryServiceObjectSecurity(service, DaclSecurityInformation, [], 0, out var needed))
        {
            return false;
        }

        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer || needed == 0)
        {
            return false;
        }

        var buffer = new byte[needed];

        if (!QueryServiceObjectSecurity(service, DaclSecurityInformation, buffer, needed, out _))
        {
            return false;
        }

        descriptor = buffer;
        return true;
    }

    // ---- interop ----

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateService(
        IntPtr manager,
        string serviceName,
        string displayName,
        uint desiredAccess,
        uint serviceType,
        uint startType,
        uint errorControl,
        string binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password);

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr service);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceObjectSecurity(
        IntPtr service,
        uint securityInformation,
        byte[] descriptor,
        uint length,
        out uint bytesNeeded);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceObjectSecurity(
        IntPtr service,
        uint securityInformation,
        byte[] descriptor);

    /// <summary>The built-in account names Windows expects, keyed by the caller's word.</summary>
    /// <remarks>
    /// A closed map rather than a pass-through. The caller's words are the declaration
    /// format's; Windows spells two of the three with a leading backslash, and letting an
    /// arbitrary string reach <see cref="CreateService"/> would be the one place this helper
    /// accepted an account it had not checked.
    /// </remarks>
    internal static IReadOnlyDictionary<string, string> Accounts { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["localSystem"] = "LocalSystem",
            ["localService"] = @"NT AUTHORITY\LocalService",
            ["networkService"] = @"NT AUTHORITY\NetworkService",
        };
}
