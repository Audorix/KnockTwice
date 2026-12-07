using System.Globalization;
using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Branding;

// Branding removal keys (LICENSE, "Attribution"). Usage:
//   new-signing-key <private-key.pem>          Creates a signing key pair. Keep the PEM file secret and backed up;
//                                               put the printed public key in BrandingSigningKeys.AudorixPublicKeys.
//   issue <private-key.pem> --licensee <name> --domain <host> [--domain <host>...] [--expires yyyy-MM-dd] [--id <id>]
//                                               Prints a key for the customer.
//   inspect <key>                              Prints what a key contains (without checking its signature).
return args switch
{
    ["new-signing-key", var path] => NewSigningKey(path),
    ["issue", var path, .. var options] => Issue(path, options),
    ["inspect", var key] => Inspect(key),
    _ => Usage(),
};

static int NewSigningKey(string path)
{
    if (File.Exists(path))
    {
        Console.Error.WriteLine($"{path} exists; refusing to overwrite a signing key.");
        return 1;
    }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
    Console.WriteLine("Private key written to " + Path.GetFullPath(path) + ". Keep it secret and backed up.");
    Console.WriteLine("Public key (add to BrandingSigningKeys.AudorixPublicKeys):");
    Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    return 0;
}

static int Issue(string path, string[] options)
{
    string? licensee = null, id = null;
    DateOnly? expires = null;
    var domains = new List<string>();
    for (var i = 0; i + 1 < options.Length; i += 2)
    {
        switch (options[i])
        {
            case "--licensee": licensee = options[i + 1]; break;
            case "--domain": domains.Add(options[i + 1].Trim().ToLowerInvariant()); break;
            case "--expires": expires = DateOnly.ParseExact(options[i + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture); break;
            case "--id": id = options[i + 1]; break;
            default: return Usage();
        }
    }

    if (options.Length % 2 != 0 || string.IsNullOrWhiteSpace(licensee) || domains.Count == 0)
    {
        return Usage();
    }

    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(path));
    var payload = new BrandingKeyPayload(BrandingKeyFormat.CurrentVersion, id ?? Guid.NewGuid().ToString("N")[..12], licensee, domains,
        DateOnly.FromDateTime(DateTime.UtcNow), expires);
    Console.WriteLine(BrandingKeyFormat.Sign(payload, key));
    return 0;
}

static int Inspect(string key)
{
    var parts = BrandingKeyFormat.Normalize(key).Split('.');
    if (parts.Length != 3)
    {
        Console.Error.WriteLine("Not a branding removal key.");
        return 1;
    }

    Console.WriteLine(System.Text.Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1])));
    return 0;
}

static int Usage()
{
    Console.Error.WriteLine("""
        Usage:
          new-signing-key <private-key.pem>
          issue <private-key.pem> --licensee <name> --domain <host> [--domain <host>...] [--expires yyyy-MM-dd] [--id <id>]
          inspect <key>
        """);
    return 2;
}
