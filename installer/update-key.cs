// The key that signs updates. Run with the .NET SDK:
//
//   dotnet run installer/update-key.cs -- new  <private key file> <public key file>
//   dotnet run installer/update-key.cs -- sign <private key file> <installer> <version>
//
// "new" refuses to replace an existing key: every installed copy trusts the old one, and could
// then never be updated again. "sign" writes <installer>.sig beside the installer.
// The signed text must stay equal to GitHubApplicationUpdater.SignedText.

#:property PublishAot=false

using System.Security.Cryptography;
using System.Text;

if (args is ["new", var privateFile, var publicFile])
{
    if (File.Exists(privateFile) || File.Exists(publicFile))
    {
        Console.Error.WriteLine("A key already exists there. It was not replaced.");
        return 1;
    }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(privateFile))!);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(publicFile))!);
    File.WriteAllText(privateFile, key.ExportPkcs8PrivateKeyPem() + "\n");
    File.WriteAllText(publicFile, key.ExportSubjectPublicKeyInfoPem() + "\n");

    Console.WriteLine($"Private key: {privateFile}");
    Console.WriteLine($"Public key:  {publicFile}");
    return 0;
}

if (args is ["sign", var keyFile, var installer, var versionText] && Version.TryParse(versionText, out var version))
{
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(keyFile));

    using var stream = File.OpenRead(installer);
    var digest = Convert.ToHexStringLower(SHA256.HashData(stream));
    var text = Encoding.ASCII.GetBytes($"DevServer {version.ToString(3)}\n{digest}\n");

    File.WriteAllText(installer + ".sig", Convert.ToBase64String(key.SignData(text, HashAlgorithmName.SHA256)) + "\n");
    Console.WriteLine($"Signed: {installer}.sig");
    return 0;
}

Console.Error.WriteLine("Usage: new <private key file> <public key file> | sign <private key file> <installer> <version>");
return 2;
