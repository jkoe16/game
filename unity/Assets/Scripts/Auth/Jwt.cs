using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace PartyWorld.Auth
{
    /// <summary>JWT 나누기·서명(RS256)·검증. 서명 검증은 서버에서만 믿는다.</summary>
    public static class Jwt
    {
        public struct Parts
        {
            public Dictionary<string, object> Header;
            public Dictionary<string, object> Payload;
            public byte[] SigningInput;
            public byte[] Signature;
        }

        public static string B64UrlEncode(byte[] data) =>
            Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static byte[] B64UrlDecode(string s)
        {
            if (s == null) return null;
            string b = s.Replace('-', '+').Replace('_', '/');
            switch (b.Length % 4)
            {
                case 2: b += "=="; break;
                case 3: b += "="; break;
                case 1: return null;
            }
            try
            {
                return Convert.FromBase64String(b);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>형식이 틀리면 false</summary>
        public static bool TrySplit(string token, out Parts parts)
        {
            parts = default;
            if (string.IsNullOrEmpty(token)) return false;
            string[] p = token.Split('.');
            if (p.Length != 3) return false;
            byte[] h = B64UrlDecode(p[0]);
            byte[] b = B64UrlDecode(p[1]);
            byte[] s = B64UrlDecode(p[2]);
            if (h == null || b == null || s == null) return false;
            parts.Header = MiniJson.ParseObject(Encoding.UTF8.GetString(h));
            parts.Payload = MiniJson.ParseObject(Encoding.UTF8.GetString(b));
            if (parts.Header == null || parts.Payload == null) return false;
            parts.SigningInput = Encoding.ASCII.GetBytes(p[0] + "." + p[1]);
            parts.Signature = s;
            return true;
        }

        /// <summary>서명 확인 없이 내용만 (클라이언트 화면 표시용)</summary>
        public static Dictionary<string, object> UnsafePayload(string token) =>
            TrySplit(token, out Parts p) ? p.Payload : new Dictionary<string, object>();

        public static string SignRs256(Dictionary<string, object> header, Dictionary<string, object> claims, RSA key)
        {
            string input = B64UrlEncode(Encoding.UTF8.GetBytes(MiniJson.Serialize(header))) + "." +
                           B64UrlEncode(Encoding.UTF8.GetBytes(MiniJson.Serialize(claims)));
            byte[] sig = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return input + "." + B64UrlEncode(sig);
        }

        public static bool VerifyRs256(Parts parts, RSA key)
        {
            try
            {
                return key.VerifyData(parts.SigningInput, parts.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch (CryptographicException)
            {
                return false;
            }
        }

        /// <summary>JWK(n, e) → RSA 공개키</summary>
        public static RSA RsaFromJwk(string n, string e)
        {
            byte[] mod = B64UrlDecode(n);
            byte[] exp = B64UrlDecode(e);
            if (mod == null || exp == null) return null;
            RSA rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = mod, Exponent = exp });
            return rsa;
        }

        /// <summary>PEM "-----BEGIN PRIVATE KEY-----" (PKCS#8) → RSA 비공개키</summary>
        public static RSA RsaFromPkcs8Pem(string pem)
        {
            if (string.IsNullOrEmpty(pem)) return null;
            const string begin = "-----BEGIN PRIVATE KEY-----";
            const string end = "-----END PRIVATE KEY-----";
            int a = pem.IndexOf(begin, StringComparison.Ordinal);
            int b = pem.IndexOf(end, StringComparison.Ordinal);
            if (a < 0 || b < a) return null;
            string body = pem.Substring(a + begin.Length, b - a - begin.Length).Replace("\n", "").Replace("\r", "").Trim();
            try
            {
                // Unity(Mono)는 ImportPkcs8PrivateKey를 지원하지 않아 DER을 직접 읽는다
                RSAParameters p = ParsePkcs8(Convert.FromBase64String(body));
                RSA rsa = RSA.Create();
                rsa.ImportParameters(p);
                return rsa;
            }
            catch (Exception ex)
            {
                LastKeyError = ex.GetType().Name + ": " + ex.Message; // 키 내용은 담지 않음
                return null;
            }
        }

        /// <summary>PKCS#8 PrivateKeyInfo { version, algorithm, OCTET STRING RSAPrivateKey { version, n, e, d, p, q, dp, dq, qinv } }</summary>
        static RSAParameters ParsePkcs8(byte[] der)
        {
            int i = 0;
            ReadHeader(der, ref i, 0x30);           // PrivateKeyInfo
            SkipElement(der, ref i, 0x02);          // version
            SkipElement(der, ref i, 0x30);          // algorithm
            ReadHeader(der, ref i, 0x04);           // privateKey OCTET STRING
            ReadHeader(der, ref i, 0x30);           // RSAPrivateKey
            SkipElement(der, ref i, 0x02);          // version
            byte[] n = ReadInt(der, ref i), e = ReadInt(der, ref i), d = ReadInt(der, ref i);
            byte[] p = ReadInt(der, ref i), q = ReadInt(der, ref i);
            byte[] dp = ReadInt(der, ref i), dq = ReadInt(der, ref i), qi = ReadInt(der, ref i);
            int half = (n.Length + 1) / 2;
            return new RSAParameters
            {
                Modulus = n, Exponent = e, D = Pad(d, n.Length),
                P = Pad(p, half), Q = Pad(q, half), DP = Pad(dp, half), DQ = Pad(dq, half), InverseQ = Pad(qi, half),
            };
        }

        static int ReadHeader(byte[] b, ref int i, byte tag)
        {
            if (b[i++] != tag) throw new FormatException("der tag");
            int len = b[i++];
            if ((len & 0x80) != 0)
            {
                int count = len & 0x7f;
                if (count > 4) throw new FormatException("der length");
                len = 0;
                for (int k = 0; k < count; k++) len = (len << 8) | b[i++];
            }
            if (len < 0 || i + len > b.Length) throw new FormatException("der length");
            return len;
        }

        static void SkipElement(byte[] b, ref int i, byte tag)
        {
            int len = ReadHeader(b, ref i, tag); // "i += ReadHeader(ref i)" 는 바뀌기 전 i를 더하므로 나눠 쓴다
            i += len;
        }

        static byte[] ReadInt(byte[] b, ref int i)
        {
            int len = ReadHeader(b, ref i, 0x02);
            int start = i;
            i += len;
            while (len > 1 && b[start] == 0) { start++; len--; } // 부호용 앞자리 0 제거
            byte[] r = new byte[len];
            Buffer.BlockCopy(b, start, r, 0, len);
            return r;
        }

        static byte[] Pad(byte[] v, int size)
        {
            if (v.Length >= size) return v;
            byte[] r = new byte[size];
            Buffer.BlockCopy(v, 0, r, size - v.Length, v.Length);
            return r;
        }

        /// <summary>마지막 키 읽기 실패 이유 (진단용)</summary>
        public static string LastKeyError = "";

        public static long NowUnix => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
