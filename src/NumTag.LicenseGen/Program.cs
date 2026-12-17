using System.Text.Json;
using NumTag.Core.Licensing;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Generators;

// NumTag.LicenseGen — CLI генерации лицензий (серверная сторона).
// Команды:
//   keygen                  — создать пару ключей Ed25519
//   issue <json> <key>      — подписать лицензию приватным ключом
//   verify <json> <pubkey>  — проверить подпись публичным ключом

if (args.Length == 0)
{
    Console.WriteLine("NumTag LicenseGen 1.0");
    Console.WriteLine("Использование:");
    Console.WriteLine("  keygen <private.key> <public.key>       создать пару ключей");
    Console.WriteLine("  issue <payload.json> <private.key>      подписать лицензию (stdout)");
    Console.WriteLine("  verify <license.json> <public.key>      проверить подпись");
    return 1;
}

try
{
    switch (args[0].ToLowerInvariant())
    {
        case "keygen":
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("keygen <private.key> <public.key>");
                return 1;
            }

            var rng = new Org.BouncyCastle.Security.SecureRandom();
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(rng));
            var keyPair = generator.GenerateKeyPair();
            var priv = (Ed25519PrivateKeyParameters)keyPair.Private;
            var pub = (Ed25519PublicKeyParameters)keyPair.Public;

            File.WriteAllBytes(args[1], priv.GetEncoded());
            File.WriteAllBytes(args[2], pub.GetEncoded());
            Console.WriteLine($"Приватный ключ: {args[1]} (хранить на сервере!)");
            Console.WriteLine($"Публичный ключ: {args[2]} (зашивается в приложение)");
            return 0;
        }

        case "issue":
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("issue <payload.json> <private.key>");
                return 1;
            }

            var payloadJson = await File.ReadAllTextAsync(args[1]);
            var payload = JsonSerializer.Deserialize<LicensePayload>(payloadJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                          ?? throw new InvalidOperationException("Не удалось прочитать payload");

            var privateKey = File.ReadAllBytes(args[2]);
            var license = new LicenseFile
            {
                LicenseId = payload.LicenseId,
                CustomerName = payload.CustomerName,
                Email = payload.Email,
                ExpiresUtc = payload.ExpiresUtc,
                HardwareFingerprint = payload.HardwareFingerprint,
                ActivationCount = payload.ActivationCount,
                MaxActivations = payload.MaxActivations,
            };
            license.Signature = LicenseSigner.Sign(payload, privateKey);

            Console.WriteLine(JsonSerializer.Serialize(license, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        case "verify":
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("verify <license.json> <public.key>");
                return 1;
            }

            var licenseJson = await File.ReadAllTextAsync(args[1]);
            var license = JsonSerializer.Deserialize<LicenseFile>(licenseJson)
                          ?? throw new InvalidOperationException("Не удалось прочитать лицензию");
            var payloadJson = LicenseSigner.Serialize(license.ToPayload());

            LicenseSigner.PublicKeyBase64 = Convert.ToBase64String(File.ReadAllBytes(args[2]));
            var payload = LicenseSigner.Verify(payloadJson, license.Signature);
            Console.WriteLine(payload != null
                ? "Подпись ДЕЙСТВИТЕЛЬНА"
                : "Подпись НЕДЕЙСТВИТЕЛЬНА");
            return payload != null ? 0 : 2;
        }

        default:
            Console.Error.WriteLine($"Неизвестная команда: {args[0]}");
            return 1;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Ошибка: {ex.Message}");
    return 1;
}
