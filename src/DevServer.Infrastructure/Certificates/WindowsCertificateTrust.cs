using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Certificates;

/// <summary>The current user's trusted roots. Changing them needs no administrator, and Windows asks.</summary>
internal sealed class WindowsCertificateTrust : ICertificateTrust
{
    private const int UserCancelled = unchecked((int)0x800704C7);

    public bool IsTrusted(byte[] certificate)
    {
        using var authority = X509CertificateLoader.LoadCertificate(certificate);
        using var store = Open(OpenFlags.ReadOnly);

        return store.Certificates.Find(X509FindType.FindByThumbprint, authority.Thumbprint, validOnly: false).Count > 0;
    }

    public bool Trust(byte[] certificate) => Change(certificate, (store, authority) => store.Add(authority));

    public bool Distrust(byte[] certificate) => Change(certificate, (store, authority) => store.Remove(authority));

    private static bool Change(byte[] certificate, Action<X509Store, X509Certificate2> change)
    {
        using var authority = X509CertificateLoader.LoadCertificate(certificate);
        using var store = Open(OpenFlags.ReadWrite);

        try
        {
            change(store, authority);
            return true;
        }
        catch (CryptographicException ex) when (ex.HResult == UserCancelled)
        {
            return false;
        }
    }

    private static X509Store Open(OpenFlags flags)
    {
        var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(flags);
        return store;
    }
}
