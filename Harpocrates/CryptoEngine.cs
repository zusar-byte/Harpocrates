using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Harpocrates
{
    /// <summary>
    /// Authenticated AES-256-CBC with HMAC-SHA256 (Encrypt-then-MAC) Stream Engine.
    /// Hardened with explicit zero-memory wiping across sensitive key arrays.
    /// </summary>
    public class CryptoEngine
    {
        public const int SaltSize = 16;
        public const int IvSize = 16;
        public const int KeySize = 32;       // 256 bits AES key
        public const int HmacKeySize = 32;   // 256 bits HMAC key
        public const int HmacTagSize = 32;   // SHA256 tag
        public const int Iterations = 100_000;
        public const int BufferSize = 64 * 1024;
        public static readonly byte[] MagicHeader = Encoding.UTF8.GetBytes("HARP1");

        public void EncryptFile(string inputPath, string outputPath, string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] iv = RandomNumberGenerator.GetBytes(IvSize);

            byte[]? passwordBytes = null;
            byte[]? derivedKeyMaterial = null;
            byte[]? encKey = null;
            byte[]? hmacKey = null;

            try
            {
                passwordBytes = Encoding.UTF8.GetBytes(password);
                derivedKeyMaterial = Rfc2898DeriveBytes.Pbkdf2(
                    passwordBytes,
                    salt,
                    Iterations,
                    HashAlgorithmName.SHA256,
                    KeySize + HmacKeySize
                );

                encKey = derivedKeyMaterial.AsSpan(0, KeySize).ToArray();
                hmacKey = derivedKeyMaterial.AsSpan(KeySize, HmacKeySize).ToArray();

                using var aes = Aes.Create();
                aes.KeySize = 256;
                aes.Key = encKey;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                string tempOut = outputPath + ".tmp";

                using (var sourceStream = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var destStream = new FileStream(tempOut, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                using (var hmac = new HMACSHA256(hmacKey))
                {
                    destStream.Write(MagicHeader);
                    destStream.Write(salt);
                    destStream.Write(iv);

                    long hmacPosition = destStream.Position;
                    byte[] placeholderTag = new byte[HmacTagSize];
                    destStream.Write(placeholderTag);

                    using (var encryptor = aes.CreateEncryptor())
                    using (var cryptoStream = new CryptoStream(destStream, encryptor, CryptoStreamMode.Write, leaveOpen: true))
                    {
                        byte[] buffer = new byte[BufferSize];
                        try
                        {
                            int read;
                            while ((read = sourceStream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                cryptoStream.Write(buffer, 0, read);
                            }
                            cryptoStream.FlushFinalBlock();
                        }
                        finally
                        {
                            CryptographicOperations.ZeroMemory(buffer);
                        }
                    }

                    destStream.Position = hmacPosition + HmacTagSize;
                    byte[] computedTag = hmac.ComputeHash(destStream);

                    destStream.Position = hmacPosition;
                    destStream.Write(computedTag);
                }

                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tempOut, outputPath);
            }
            finally
            {
                if (passwordBytes != null) CryptographicOperations.ZeroMemory(passwordBytes);
                if (derivedKeyMaterial != null) CryptographicOperations.ZeroMemory(derivedKeyMaterial);
                if (encKey != null) CryptographicOperations.ZeroMemory(encKey);
                if (hmacKey != null) CryptographicOperations.ZeroMemory(hmacKey);
                CryptographicOperations.ZeroMemory(salt);
                CryptographicOperations.ZeroMemory(iv);
            }
        }

        public bool DecryptFile(string inputPath, string outputPath, string password)
        {
            using var sourceStream = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);

            byte[] header = new byte[MagicHeader.Length];
            try
            {
                sourceStream.ReadExactly(header);
            }
            catch (EndOfStreamException)
            {
                return false;
            }

            if (!CryptographicOperations.FixedTimeEquals(header, MagicHeader))
            {
                return false;
            }

            byte[] salt = new byte[SaltSize];
            byte[] iv = new byte[IvSize];
            byte[] storedHmac = new byte[HmacTagSize];

            try
            {
                sourceStream.ReadExactly(salt);
                sourceStream.ReadExactly(iv);
                sourceStream.ReadExactly(storedHmac);
            }
            catch (EndOfStreamException)
            {
                return false;
            }

            byte[]? passwordBytes = null;
            byte[]? derivedKeyMaterial = null;
            byte[]? encKey = null;
            byte[]? hmacKey = null;

            try
            {
                passwordBytes = Encoding.UTF8.GetBytes(password);
                derivedKeyMaterial = Rfc2898DeriveBytes.Pbkdf2(
                    passwordBytes,
                    salt,
                    Iterations,
                    HashAlgorithmName.SHA256,
                    KeySize + HmacKeySize
                );

                encKey = derivedKeyMaterial.AsSpan(0, KeySize).ToArray();
                hmacKey = derivedKeyMaterial.AsSpan(KeySize, HmacKeySize).ToArray();

                long payloadStartPos = sourceStream.Position;
                using (var hmac = new HMACSHA256(hmacKey))
                {
                    byte[] computedHmac = hmac.ComputeHash(sourceStream);
                    if (!CryptographicOperations.FixedTimeEquals(storedHmac, computedHmac))
                    {
                        return false;
                    }
                }

                sourceStream.Position = payloadStartPos;

                using var aes = Aes.Create();
                aes.KeySize = 256;
                aes.Key = encKey;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                string tempOut = outputPath + ".tmp";
                try
                {
                    using (var destStream = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var decryptor = aes.CreateDecryptor())
                    using (var cryptoStream = new CryptoStream(sourceStream, decryptor, CryptoStreamMode.Read))
                    {
                        byte[] buffer = new byte[BufferSize];
                        try
                        {
                            int read;
                            while ((read = cryptoStream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                destStream.Write(buffer, 0, read);
                            }
                        }
                        finally
                        {
                            CryptographicOperations.ZeroMemory(buffer);
                        }
                    }

                    if (File.Exists(outputPath)) File.Delete(outputPath);
                    File.Move(tempOut, outputPath);
                    return true;
                }
                catch
                {
                    if (File.Exists(tempOut)) File.Delete(tempOut);
                    return false;
                }
            }
            finally
            {
                if (passwordBytes != null) CryptographicOperations.ZeroMemory(passwordBytes);
                if (derivedKeyMaterial != null) CryptographicOperations.ZeroMemory(derivedKeyMaterial);
                if (encKey != null) CryptographicOperations.ZeroMemory(encKey);
                if (hmacKey != null) CryptographicOperations.ZeroMemory(hmacKey);
                CryptographicOperations.ZeroMemory(salt);
                CryptographicOperations.ZeroMemory(iv);
                CryptographicOperations.ZeroMemory(storedHmac);
            }
        }
    }
}