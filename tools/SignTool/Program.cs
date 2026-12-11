using System.Security.Cryptography;

// Vetra sürüm imzalama aracı. Özel anahtar yalnızca ~/.vetra-signing/private.key içinde durur (depoya/CI'a girmez).
//   dotnet run --project tools/SignTool -- init
//   dotnet run --project tools/SignTool -- sign <SHA256SUMS.txt>
var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vetra-signing");
var keyFile = Path.Combine(dir, "private.key");

if (args.Length >= 1 && args[0] == "init")
{
    if (File.Exists(keyFile)) { Console.Error.WriteLine("Zaten bir anahtar var, üzerine yazılmadı: " + keyFile); return 1; }
    Directory.CreateDirectory(dir);
    using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    File.WriteAllBytes(keyFile, ec.ExportPkcs8PrivateKey());
    Console.WriteLine("Özel anahtar: " + keyFile + "  (YEDEKLEYİN, kimseyle paylaşmayın)");
    Console.WriteLine("Açık anahtar (Updater.cs PublicKeyBase64):");
    Console.WriteLine(Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));
    return 0;
}
if (args.Length >= 2 && args[0] == "sign")
{
    using var ec = ECDsa.Create();
    ec.ImportPkcs8PrivateKey(File.ReadAllBytes(keyFile), out _);
    var sig = ec.SignData(File.ReadAllBytes(args[1]), HashAlgorithmName.SHA256); // IEEE P1363 (r||s), 64 bayt
    File.WriteAllBytes(args[1] + ".sig", sig);
    Console.WriteLine("İmzalandı: " + args[1] + ".sig");
    return 0;
}
Console.Error.WriteLine("Kullanım: init | sign <dosya>");
return 2;
