using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the shipped PHP configuration must say for PHP to start, and to reach the network.</summary>
public sealed class PhpTemplateTests
{
    [Fact]
    public void Each_installation_has_an_opcode_cache_of_its_own()
    {
        // Found 2026-12-22 by running it: with another copy of PHP 8.5.9 open under the same
        // user, this one exited at once. Services run as the user (CR-49), so that is ordinary.
        Assert.Contains("opcache.cache_id = \"{extensionDir}\"", File.ReadAllLines(Template("php.ini.template")));
    }

    [Fact]
    public void Php_is_pointed_at_a_usable_list_of_certificate_authorities()
    {
        // PHP for Windows ships with none and then refuses every https:// address. curl and the
        // stream functions read different settings, so one alone fixes half of it.
        var configuration = File.ReadAllLines(Template("php.ini.template"));

        Assert.Contains("curl.cainfo = \"{trustedCertificates}\"", configuration);
        Assert.Contains("openssl.cafile = \"{trustedCertificates}\"", configuration);

        var authorities = new X509Certificate2Collection();
        authorities.ImportFromPemFile(Template("cacert.pem"));

        // Enough of them still valid that this is the real list and not a stub or a stale one.
        Assert.True(authorities.Count(authority => authority.NotAfter > DateTime.Now) >= 100);
        Assert.DoesNotContain(authorities, authority => authority.HasPrivateKey);
    }

    private static string Template(string name)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.NotNull(current);

        return Path.Combine(current.FullName, "src", "DevServer.App", "Content", "Templates", name);
    }
}
