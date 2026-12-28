using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace WinputLan.Core
{
    // SRP-6a group and hash. The app uses only the 3072-bit group with SHA-256; the 1024-bit group with SHA-1
    // exists so the tests can check this implementation against the RFC 5054 appendix B vectors.
    public sealed class SrpGroup
    {
        public static readonly SrpGroup Rfc5054Bits3072Sha256 = new SrpGroup(
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74"
            + "020BBEA63B139B22514A08798E3404DDEF9519B3CD3A431B302B0A6DF25F1437"
            + "4FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED"
            + "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF05"
            + "98DA48361C55D39A69163FA8FD24CF5F83655D23DCA3AD961C62F356208552BB"
            + "9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B"
            + "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF695581718"
            + "3995497CEA956AE515D2261898FA051015728E5A8AAAC42DAD33170D04507A33"
            + "A85521ABDF1CBA64ECFB850458DBEF0A8AEA71575D060C7DB3970F85A6E1E4C7"
            + "ABF5AE8CDB0933D71E8C94E04A25619DCEE3D2261AD2EE6BF12FFA06D98A0864"
            + "D87602733EC86A64521F2B18177B200CBBE117577A615D6C770988C0BAD946E2"
            + "08E24FA074E5AB3143DB5BFCE0FD108E4B82D120A93AD2CAFFFFFFFFFFFFFFFF", 5, SHA256.Create);

        public static readonly SrpGroup Rfc5054Bits1024Sha1 = new SrpGroup(
            "EEAF0AB9ADB38DD69C33F80AFA8FC5E86072618775FF3C0B9EA2314C9C256576"
            + "D674DF7496EA81D3383B4813D692C6E0E0D5D8E250B98BE48E495C1D6089DAD1"
            + "5DC7D7B46154D6B6CE8EF4AD69B15D4982559B297BCF1885C529F566660E57EC"
            + "68EDBC3C05726CC02FD4CBF4976EAA9AFD5138FE8376435B9FC61D2FC0EB06E3", 2, SHA1.Create);

        private readonly Func<HashAlgorithm> _hash;

        private SrpGroup(string modulusHex, int generator, Func<HashAlgorithm> hash)
        {
            _hash = hash;
            Length = modulusHex.Length / 2;
            var modulus = new byte[Length];
            for (var i = 0; i < Length; i++) modulus[i] = Convert.ToByte(modulusHex.Substring(i * 2, 2), 16);
            N = ToInteger(modulus);
            G = generator;
            K = ToInteger(Hash(modulus, Pad(G)));
        }

        // Size in bytes of the modulus and of every public value on the wire.
        public int Length { get; }
        internal BigInteger N { get; }
        internal BigInteger G { get; }
        // Multiplier k = H(N | PAD(g)).
        internal BigInteger K { get; }

        internal byte[] Hash(params byte[][] parts)
        {
            using (var hash = _hash())
            {
                foreach (var part in parts) hash.TransformBlock(part, 0, part.Length, null, 0);
                hash.TransformFinalBlock(new byte[0], 0, 0);
                return hash.Hash;
            }
        }

        // x = H(salt | H(identity | ":" | password))
        internal BigInteger PrivateKey(string identity, string password, byte[] salt)
        {
            var secret = Encoding.UTF8.GetBytes(identity + ":" + password);
            var inner = Hash(secret);
            try { return ToInteger(Hash(salt, inner)); }
            finally { Array.Clear(secret, 0, secret.Length); Array.Clear(inner, 0, inner.Length); }
        }

        // u = H(PAD(A) | PAD(B)); a zero u would cancel the password out of the exchange.
        internal BigInteger Scramble(byte[] clientPublic, byte[] serverPublic)
        {
            var u = ToInteger(Hash(clientPublic, serverPublic));
            if (u.IsZero) throw new CryptographicException("SRP scrambling parameter is invalid.");
            return u;
        }

        // A public value must be one full-width residue, and not a multiple of N, which would fix the shared secret.
        internal BigInteger ReadPublic(byte[] value)
        {
            if (value == null || value.Length != Length) throw new CryptographicException("SRP public value has the wrong length.");
            var number = ToInteger(value);
            if ((number % N).IsZero || number >= N) throw new CryptographicException("SRP public value is invalid.");
            return number;
        }

        internal byte[] Pad(BigInteger value)
        {
            var little = value.ToByteArray();
            var result = new byte[Length];
            for (var i = 0; i < little.Length; i++)
            {
                if (i < Length) result[Length - 1 - i] = little[i];
                else if (little[i] != 0) throw new CryptographicException("SRP value does not fit the group.");
            }
            return result;
        }

        internal static BigInteger ToInteger(byte[] bigEndian)
        {
            var little = new byte[bigEndian.Length + 1];
            for (var i = 0; i < bigEndian.Length; i++) little[i] = bigEndian[bigEndian.Length - 1 - i];
            return new BigInteger(little);
        }

        internal static BigInteger RandomExponent()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            // Top bit set: always a full 256-bit exponent, as RFC 5054 asks.
            bytes[0] |= 0x80;
            var value = ToInteger(bytes);
            Array.Clear(bytes, 0, bytes.Length);
            return value;
        }
    }

    // The side that types the password. One instance is one attempt.
    public sealed class SrpClient
    {
        private readonly SrpGroup _group;
        private readonly string _identity;
        private readonly string _password;
        private readonly BigInteger _a;

        public SrpClient(SrpGroup group, string identity, string password) : this(group, identity, password, null) { }

        // The private exponent is given only by the test vectors.
        public SrpClient(SrpGroup group, string identity, string password, byte[] privateExponent)
        {
            _group = group ?? throw new ArgumentNullException("group");
            _identity = identity ?? throw new ArgumentNullException("identity");
            _password = password ?? throw new ArgumentNullException("password");
            _a = privateExponent == null ? SrpGroup.RandomExponent() : SrpGroup.ToInteger(privateExponent);
            PublicValue = group.Pad(BigInteger.ModPow(group.G, _a, group.N));
        }

        public byte[] PublicValue { get; }

        // S = (B - k * g^x) ^ (a + u * x) mod N
        public byte[] ComputeSecret(byte[] salt, byte[] serverPublic)
        {
            if (salt == null || salt.Length < 16) throw new CryptographicException("SRP salt is invalid.");
            var b = _group.ReadPublic(serverPublic);
            var u = _group.Scramble(PublicValue, serverPublic);
            var x = _group.PrivateKey(_identity, _password, salt);
            var root = (b - _group.K * BigInteger.ModPow(_group.G, x, _group.N)) % _group.N;
            if (root.Sign < 0) root += _group.N;
            return _group.Pad(BigInteger.ModPow(root, _a + u * x, _group.N));
        }
    }

    // The side that shows the password: it makes a fresh salt and verifier for this one attempt.
    public sealed class SrpServer
    {
        private readonly SrpGroup _group;
        private readonly BigInteger _b;
        private readonly BigInteger _verifier;

        public SrpServer(SrpGroup group, string identity, string password) : this(group, identity, password, NewSalt(), null) { }

        // The salt and private exponent are given only by the test vectors.
        public SrpServer(SrpGroup group, string identity, string password, byte[] salt, byte[] privateExponent)
        {
            _group = group ?? throw new ArgumentNullException("group");
            if (identity == null) throw new ArgumentNullException("identity");
            if (password == null) throw new ArgumentNullException("password");
            Salt = salt ?? throw new ArgumentNullException("salt");
            _verifier = BigInteger.ModPow(group.G, group.PrivateKey(identity, password, salt), group.N);
            _b = privateExponent == null ? SrpGroup.RandomExponent() : SrpGroup.ToInteger(privateExponent);
            PublicValue = group.Pad((group.K * _verifier + BigInteger.ModPow(group.G, _b, group.N)) % group.N);
        }

        public byte[] Salt { get; }
        public byte[] PublicValue { get; }

        // S = (A * v^u) ^ b mod N
        public byte[] ComputeSecret(byte[] clientPublic)
        {
            var a = _group.ReadPublic(clientPublic);
            var u = _group.Scramble(clientPublic, PublicValue);
            return _group.Pad(BigInteger.ModPow(a * BigInteger.ModPow(_verifier, u, _group.N) % _group.N, _b, _group.N));
        }

        private static byte[] NewSalt()
        {
            var salt = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(salt);
            return salt;
        }
    }
}
