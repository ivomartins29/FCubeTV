using System;
using System.Linq;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace WPFWebApp.Services;

/// <summary>
/// Checks that the device at the other end really is a Cast device. Its TLS certificate is self-signed, so
/// it proves itself by signing that certificate with a key that Google's Cast authority vouches for.
/// Revocation lists are not checked.
/// </summary>
public static class CastAuth
{
    public const string Space = "urn:x-cast:com.google.cast.tp.deviceauth";

    // "Cast Root CA" and "Eureka Root CA", from the Open Screen project (cast/common/certificate, BSD licence).
    private static readonly X509Certificate2[] GoogleRoots =
    {
        Root(
        "MIIDxTCCAq2gAwIBAgIBAjANBgkqhkiG9w0BAQUFADB1MQswCQYDVQQGEwJVUzETMBEGA1UECAwKQ2FsaWZvcm5pYTEWMBQGA1UE" +
        "BwwNTW91bnRhaW4gVmlldzETMBEGA1UECgwKR29vZ2xlIEluYzENMAsGA1UECwwEQ2FzdDEVMBMGA1UEAwwMQ2FzdCBSb290IENB" +
        "MB4XDTE0MDQwMjE3MzQyNloXDTM0MDMyODE3MzQyNlowdTELMAkGA1UEBhMCVVMxEzARBgNVBAgMCkNhbGlmb3JuaWExFjAUBgNV" +
        "BAcMDU1vdW50YWluIFZpZXcxEzARBgNVBAoMCkdvb2dsZSBJbmMxDTALBgNVBAsMBENhc3QxFTATBgNVBAMMDENhc3QgUm9vdCBD" +
        "QTCCASIwDQYJKoZIhvcNAQEBBQADggEPADCCAQoCggEBALrZZZ3aOdPBd/bU0K6PWAhoOUqV7XDP/XkIqarl6binLaBnR4qeyc9w" +
        "swWHaRHscJiXw+bDw+u9xrA9/E/BXjif2s9zMAZbeTfBXoyHR5SaQZIq1pXEcVwnXQixgMaSvRvjQZeh7HWfVZ4+n48cx2VkB9Oz" +
        "lqEEn5HE3gp7bNnIwHgxoBlCqeiD48788c7CLiRGlQkZysBGsuUButdP87/2aa2ZBPqgBzkO5t9RRwfA5KlcS5TFL7OgMH/nlWuy" +
        "rzIN8YzVbct7R6cIq8sno03PSlrxBdH4YsUQKnRpquZLlvub2GPkWGbTrYpu/3te+aVWHi2CMVvw4iTmQUofrhMCAwEAAaNgMF4w" +
        "DwYDVR0TBAgwBgEB/wIBAjAdBgNVHQ4EFgQUfJoefd95VLzXzF7KmYZFeWV0KBkwHwYDVR0jBBgwFoAUfJoefd95VLzXzF7KmYZF" +
        "eWV0KBkwCwYDVR0PBAQDAgEGMA0GCSqGSIb3DQEBBQUAA4IBAQCA9Fr7PSgZUSDX1PsSl0pl8lg1kncwavHXtlEaf5rNx3sDQq1V" +
        "agCv8OEGwr1reHXb/kERU0o5u5o6xlk0Lywz47LWXH/deOtxWznag5DFMeI/I+/a6ystd17ew0PSyWtZgsrV7fqhZFvL8Q0aYuGc" +
        "6KcYcPBfF5b47Ybbrh3gzz5dLu4WbZUrPP2X8wVaJGhNObb45Fi69eAmeFHFW11OCeVsR4t6Wi6JU+bMNlsmPPhyQwKC0ivN8NOj" +
        "7BM+UtWDPQfcHUNlejMCAaPOt9ZgUTsJwiOKMv6YGWBik4XNNEbb1SMPedp3ACoCbYNYzgN3NeGjIJPCSqKkRhx1LB9N"),
        Root(
        "MIIDwzCCAqugAwIBAgIBATANBgkqhkiG9w0BAQUFADB8MQswCQYDVQQGEwJVUzETMBEGA1UECAwKQ2FsaWZvcm5pYTEWMBQGA1UE" +
        "BwwNTW91bnRhaW4gVmlldzETMBEGA1UECgwKR29vZ2xlIEluYzESMBAGA1UECwwJR29vZ2xlIFRWMRcwFQYDVQQDDA5FdXJla2Eg" +
        "Um9vdCBDQTAeFw0xMjEyMTcyMjM5MzNaFw0zMjEyMTIyMjM5MzNaMHwxCzAJBgNVBAYTAlVTMRMwEQYDVQQIDApDYWxpZm9ybmlh" +
        "MRYwFAYDVQQHDA1Nb3VudGFpbiBWaWV3MRMwEQYDVQQKDApHb29nbGUgSW5jMRIwEAYDVQQLDAlHb29nbGUgVFYxFzAVBgNVBAMM" +
        "DkV1cmVrYSBSb290IENBMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAuRHQ6hLcMuHfXDNrGXMdnZ7QOXa/pYQJpv1u" +
        "bencjzZO6YgCvZ/06ET9TPWaAlZqRypjbFhFzHxmJNx5ecMqpLKLoPeitc0Gftu+7AyG8g0kYHSEyikjhALYp+078ewmR1TjsS3m" +
        "ZA/2csXpmFIXwPzyLCDIQPhHyTKeO5exi/WYJHBjZhnBUugEBT1fjbzYS693mG8feNG2UCdN5OwUaWcfWK+poBEmPJQyB3/X6Wkf" +
        "rj9PY4qPidbyGXhcIY6xtlfYwOHufW7d8ToKavG6//mDL9y1pCAXYzbvyGIZzFbOsuoxiUt4WMG/AxOZ4BLyiKqblNrddnkXHjTR" +
        "CsQHRQIDAQABo1AwTjAdBgNVHQ4EFgQURE4qR1jYuUiR9k/OdKkdMpqNjekwHwYDVR0jBBgwFoAURE4qR1jYuUiR9k/OdKkdMpqN" +
        "jekwDAYDVR0TBAUwAwEB/zANBgkqhkiG9w0BAQUFAAOCAQEAP8gmoG5cBUB5oZipM95odIXurrccM1mwEd6f9E/T61EJfUd+blGF" +
        "9FTNg5glsbqwV+yT2xLi7FFJepZzm8iWbYWM0+E8+jLiWAx3bYcMNAGqMKl24MDn214b6RAwpOAJSSa5WM1aB+VQdd6aO/ZTfrFT" +
        "XkUnTxfjCDOyUAq79PwllyneQXUw+nc4qmWKc0/qEXvrfBdgJw68PnZS2IvtGvjrN7sR/a5wFwr+4K0Gsx9pinIEwsAzC9YvY0wz" +
        "ERS4YjaIxQNlARmj7wC7bw6S/zQcodYx0Fxen5l9x8q9fHIL9Fylfm4EqNKZLFEBFP6iSPB+voQNtNPi8w593ov1Mw==")
    };

    private static X509Certificate2 Root(string base64) =>
        X509CertificateLoader.LoadCertificate(Convert.FromBase64String(base64));

    /// <summary>A DeviceAuthMessage asking the device to sign with this nonce, using SHA-256.</summary>
    public static byte[] Challenge(byte[] nonce)
    {
        var challenge = new byte[] { 0x08, 1, 0x12, (byte)nonce.Length }.Concat(nonce).Concat(new byte[] { 0x18, 1 }).ToArray();
        return new byte[] { 0x0A, (byte)challenge.Length }.Concat(challenge).ToArray();
    }

    /// <summary>Throws <see cref="AuthenticationException"/> unless the reply proves a genuine device.</summary>
    /// <param name="reply">The DeviceAuthMessage the device answered with.</param>
    /// <param name="peer">The certificate the TLS connection was made with.</param>
    public static void Verify(byte[] reply, byte[] nonce, byte[] peer, X509Certificate2[]? roots = null)
    {
        try
        {
            var response = Fields(reply).Single(field => field.Number == 2).Bytes;
            byte[] signature = Array.Empty<byte>(), echoed = Array.Empty<byte>(), device = Array.Empty<byte>();
            var hash = HashAlgorithmName.SHA1;
            using var chain = new X509Chain();
            foreach (var (number, value, bytes) in Fields(response))
            {
                if (number == 1) signature = bytes;
                else if (number == 2) device = bytes;
                else if (number == 3) chain.ChainPolicy.ExtraStore.Add(X509CertificateLoader.LoadCertificate(bytes));
                else if (number == 5) echoed = bytes;
                else if (number == 6 && value == 1) hash = HashAlgorithmName.SHA256;
            }

            // Older devices leave the nonce out; the signature still covers this connection's certificate.
            if (echoed.Length > 0 && !echoed.SequenceEqual(nonce))
                throw new AuthenticationException("The device answered a different challenge.");

            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots ?? GoogleRoots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            using var certificate = X509CertificateLoader.LoadCertificate(device);
            if (!chain.Build(certificate))
                throw new AuthenticationException("The device's certificate isn't from a Cast authority: "
                    + string.Join(", ", chain.ChainStatus.Select(status => status.Status)));

            using var key = certificate.GetRSAPublicKey();
            if (key == null || !key.VerifyData(echoed.Concat(peer).ToArray(), signature, hash, RSASignaturePadding.Pkcs1))
                throw new AuthenticationException("The device's signature doesn't match this connection.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                              or IndexOutOfRangeException or OverflowException or CryptographicException)
        {
            throw new AuthenticationException("The device didn't prove that it is a Cast device.", exception);
        }
    }

    // Protobuf, as far as these messages use it: numbers and length-prefixed bytes.
    private static System.Collections.Generic.IEnumerable<(int Number, int Value, byte[] Bytes)> Fields(byte[] message)
    {
        var position = 0;
        int Varint()
        {
            int value = 0, shift = 0;
            byte next;
            do
            {
                next = message[position++];
                value |= (next & 0x7F) << shift;
                shift += 7;
            } while (next >= 0x80);
            return value;
        }

        while (position < message.Length)
        {
            var tag = Varint();
            if ((tag & 7) == 0)
                yield return (tag >> 3, Varint(), Array.Empty<byte>());
            else if ((tag & 7) == 2)
            {
                var length = Varint();
                var bytes = message.AsSpan(position, length).ToArray();
                position += bytes.Length;
                yield return (tag >> 3, 0, bytes);
            }
            else
                throw new AuthenticationException("Unexpected data from the device.");
        }
    }
}
