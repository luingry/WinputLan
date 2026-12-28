using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WinputLan.Core
{
    // Pairing by access code, protocol version 3: SRP-6a (RFC 5054, 3072-bit group, SHA-256). Neither side ever
    // sends anything that depends on the code alone, so one connection can test one code and nothing can be
    // checked afterwards. The shared secret only becomes useful through the keys below, which are bound to both
    // device ids, both TLS certificates, both nonces, both names and the whole SRP exchange.
    public static class CodePairing
    {
        public const string OfferToken = "pair3";
        public const string ExchangeToken = "srp";
        private const string SrpIdentity = "winput-lan";

        public static SrpServer CreateServer(string normalizedCode) { return new SrpServer(SrpGroup.Rfc5054Bits3072Sha256, SrpIdentity, RequireCode(normalizedCode)); }
        public static SrpClient CreateClient(string normalizedCode) { return new SrpClient(SrpGroup.Rfc5054Bits3072Sha256, SrpIdentity, RequireCode(normalizedCode)); }

        public static byte[] Transcript(string controllerId, string targetId, string controllerFingerprint, string targetFingerprint, byte[] controllerNonce, byte[] targetNonce,
            string encodedControllerName, string encodedTargetName, byte[] salt, byte[] controllerPublic, byte[] targetPublic)
        {
            var values = new[] { controllerId, targetId, controllerFingerprint, targetFingerprint };
            if (values.Any(string.IsNullOrWhiteSpace) || encodedControllerName == null || encodedTargetName == null) throw new ArgumentException("Pairing transcript is incomplete.");
            if (controllerNonce == null || targetNonce == null || controllerNonce.Length != 32 || targetNonce.Length != 32) throw new ArgumentException("Pairing nonces must be 32 bytes.");
            var lines = new[] { "winput-lan/pairing/v3" }.Concat(values).Concat(new[]
            {
                Convert.ToBase64String(controllerNonce), Convert.ToBase64String(targetNonce), encodedControllerName, encodedTargetName,
                Convert.ToBase64String(salt), Convert.ToBase64String(controllerPublic), Convert.ToBase64String(targetPublic)
            });
            return Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");
        }

        private static string RequireCode(string normalizedCode)
        {
            if (!AccessCode.IsValid(normalizedCode)) throw new ArgumentException("Access code is invalid.", "normalizedCode");
            return normalizedCode;
        }
    }

    // Keys of one code pairing: one confirmation per side, and the long-term key for trusted reconnections.
    public sealed class CodePairingKeys
    {
        private CodePairingKeys(byte[] controllerProof, byte[] targetProof, byte[] trustKey) { ControllerProof = controllerProof; TargetProof = targetProof; TrustKey = trustKey; }

        public byte[] ControllerProof { get; }
        public byte[] TargetProof { get; }
        public byte[] TrustKey { get; }

        // Clears the shared secret: it has no use beyond this derivation.
        public static CodePairingKeys Derive(byte[] sharedSecret, byte[] transcript)
        {
            if (sharedSecret == null || sharedSecret.Length == 0) throw new ArgumentException("Shared secret is required.", "sharedSecret");
            if (transcript == null || transcript.Length == 0) throw new ArgumentException("Transcript is required.", "transcript");
            try
            {
                byte[] salt;
                using (var sha = SHA256.Create()) salt = sha.ComputeHash(transcript);
                return new CodePairingKeys(
                    Confirm(HkdfSha256.Derive(sharedSecret, salt, "winput-lan/pairing/v3/controller", 32), transcript),
                    Confirm(HkdfSha256.Derive(sharedSecret, salt, "winput-lan/pairing/v3/target", 32), transcript),
                    HkdfSha256.Derive(sharedSecret, salt, "winput-lan/trust/v2", WinputLan.Core.TrustKey.Length));
            }
            finally { Array.Clear(sharedSecret, 0, sharedSecret.Length); }
        }

        private static byte[] Confirm(byte[] key, byte[] transcript)
        {
            using (var hmac = new HMACSHA256(key))
                try { return hmac.ComputeHash(transcript); } finally { Array.Clear(key, 0, key.Length); }
        }
    }

    public static class ConstantTime
    {
        public static bool Equal(byte[] expected, byte[] actual)
        {
            if (expected == null || actual == null || expected.Length != actual.Length) return false;
            var diff = 0;
            for (var i = 0; i < expected.Length; i++) diff |= expected[i] ^ actual[i];
            return diff == 0;
        }
    }
}
