using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace NumTag.Core.Licensing;

/// <summary>
/// Офлайн-лицензия с асимметричной подписью (Ed25519).
/// Приватный ключ хранится только на сервере активации;
/// в клиенте — только публичный ключ для проверки подписи.
/// </summary>
public class LicenseFile
{
    public string LicenseId { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
    public string HardwareFingerprint { get; set; } = "";
    public int ActivationCount { get; set; }
    public int MaxActivations { get; set; } = 3;

    /// <summary>Подпись payload (Ed25519), base64.</summary>
    public string Signature { get; set; } = "";

    public LicensePayload ToPayload() => new()
    {
        LicenseId = LicenseId,
        CustomerName = CustomerName,
        Email = Email,
        ExpiresUtc = ExpiresUtc,
        HardwareFingerprint = HardwareFingerprint,
        ActivationCount = ActivationCount,
        MaxActivations = MaxActivations
    };
}

/// <summary>Сериализуемая модель лицензии для подписи.</summary>
public class LicensePayload
{
    public string LicenseId { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
    public string HardwareFingerprint { get; set; } = "";
    public int ActivationCount { get; set; }
    public int MaxActivations { get; set; } = 3;
}

/// <summary>
/// Подпись и проверка лицензий (Ed25519). Публичный ключ зашит в сборку
/// (замещается реальным ключом при релизной сборке).
/// </summary>
public static class LicenseSigner
{
    /// <summary>Base64 публичного ключа Ed25519; подставляется при сборке релиза.</summary>
    public static string PublicKeyBase64 { get; set; } = "REPLACE_WITH_REAL_PUBLIC_KEY";

    /// <summary>Каноническая сериализация payload (стабильный порядок полей).</summary>
    public static string Serialize(LicensePayload payload)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("licenseId", payload.LicenseId);
            writer.WriteString("customerName", payload.CustomerName);
            writer.WriteString("email", payload.Email);
            writer.WriteString("expiresUtc", payload.ExpiresUtc.ToString("O"));
            writer.WriteString("hardwareFingerprint", payload.HardwareFingerprint);
            writer.WriteNumber("activationCount", payload.ActivationCount);
            writer.WriteNumber("maxActivations", payload.MaxActivations);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Подписывает payload приватным ключом (используется только LicenseGen/сервером).</summary>
    public static string Sign(LicensePayload payload, byte[] privateKey)
    {
        var json = Serialize(payload);
        var signer = new Ed25519Signer();
        signer.Init(true, new Ed25519PrivateKeyParameters(privateKey, 0));
        var data = Encoding.UTF8.GetBytes(json);
        signer.BlockUpdate(data, 0, data.Length);
        var signature = signer.GenerateSignature();
        return Convert.ToBase64String(signature);
    }

    /// <summary>
    /// Проверяет лицензию: подпись + (опционально) привязка к железу + срок.
    /// Возвращает payload или null.
    /// </summary>
    public static LicensePayload? Verify(string payloadJson, string signatureBase64, string? expectedFingerprint = null)
    {
        try
        {
            if (PublicKeyBase64 == "REPLACE_WITH_REAL_PUBLIC_KEY")
                return null; // не настроен ключ — лицензии не проходят

            var signature = Convert.FromBase64String(signatureBase64);
            var publicKeyBytes = Convert.FromBase64String(PublicKeyBase64);

            var signer = new Ed25519Signer();
            signer.Init(false, new Ed25519PublicKeyParameters(publicKeyBytes, 0));
            var data = Encoding.UTF8.GetBytes(payloadJson);
            signer.BlockUpdate(data, 0, data.Length);
            if (!signer.VerifySignature(signature))
                return null;

            var payload = JsonSerializer.Deserialize<LicensePayload>(payloadJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (payload == null) return null;

            if (!string.IsNullOrEmpty(expectedFingerprint) &&
                !string.Equals(payload.HardwareFingerprint, expectedFingerprint, StringComparison.Ordinal))
                return null;

            if (payload.ExpiresUtc <= DateTime.UtcNow && payload.ExpiresUtc != default)
                return null;

            return payload;
    }
        catch
        {
            return null;
        }
    }
}
