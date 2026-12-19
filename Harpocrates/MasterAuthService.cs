using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Harpocrates
{
    public class MasterAuthService
    {
        private const int SaltSize = 16;
        private const int KeySize = 32;
        private const int Iterations = 600_000;
        public const int MinPasswordLength = 8;
        private static readonly HashAlgorithmName Algorithm = HashAlgorithmName.SHA256;
        private const char Delimiter = ':';

        private readonly string _storageDirectory;
        private readonly string _storageFilePath;
        private readonly string _settingsFilePath;

        public MasterAuthService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _storageDirectory = Path.Combine(appData, "Harpocrates");

            if (!Directory.Exists(_storageDirectory))
            {
                Directory.CreateDirectory(_storageDirectory);
            }

            _storageFilePath = Path.Combine(_storageDirectory, "master.dat");
            _settingsFilePath = Path.Combine(_storageDirectory, "settings.dat");
        }

        public bool IsMasterPasswordConfigured()
        {
            return File.Exists(_storageFilePath) && new FileInfo(_storageFilePath).Length > 0;
        }

        public bool IsAuthPromptEnabled()
        {
            if (!IsMasterPasswordConfigured())
                return false;

            if (!File.Exists(_settingsFilePath))
                return true;

            byte[]? plainBytes = null;
            try
            {
                byte[] protectedBytes = File.ReadAllBytes(_settingsFilePath);
                plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                return bool.Parse(Encoding.UTF8.GetString(plainBytes));
            }
            catch
            {
                return true;
            }
            finally
            {
                if (plainBytes != null) CryptographicOperations.ZeroMemory(plainBytes);
            }
        }

        public void SetAuthPromptEnabled(bool isEnabled)
        {
            byte[] plainBytes = Encoding.UTF8.GetBytes(isEnabled.ToString());
            try
            {
                byte[] protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);

                if (File.Exists(_settingsFilePath))
                {
                    SetFileAccessRules(_settingsFilePath, allowDelete: true);
                }

                File.WriteAllBytes(_settingsFilePath, protectedBytes);
                SetFileAccessRules(_settingsFilePath, allowDelete: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }

        public void RegisterMasterPassword(string password)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
                throw new ArgumentException($"Password must be at least {MinPasswordLength} characters long.", nameof(password));

            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[]? passwordBytes = null;
            byte[]? hash = null;
            byte[]? plainBytes = null;

            try
            {
                passwordBytes = Encoding.UTF8.GetBytes(password);
                hash = Rfc2898DeriveBytes.Pbkdf2(
                    passwordBytes,
                    salt,
                    Iterations,
                    Algorithm,
                    KeySize
                );

                string payload = string.Join(
                    Delimiter,
                    Iterations,
                    Convert.ToBase64String(salt),
                    Convert.ToBase64String(hash)
                );

                plainBytes = Encoding.UTF8.GetBytes(payload);
                byte[] protectedBytes = ProtectedData.Protect(
                    plainBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser
                );

                if (File.Exists(_storageFilePath))
                {
                    SetFileAccessRules(_storageFilePath, allowDelete: true);
                }

                File.WriteAllBytes(_storageFilePath, protectedBytes);
                SetFileAccessRules(_storageFilePath, allowDelete: false);

                SetAuthPromptEnabled(true);
            }
            finally
            {
                if (passwordBytes != null) CryptographicOperations.ZeroMemory(passwordBytes);
                if (hash != null) CryptographicOperations.ZeroMemory(hash);
                if (plainBytes != null) CryptographicOperations.ZeroMemory(plainBytes);
                CryptographicOperations.ZeroMemory(salt);
            }
        }

        public bool ValidateMasterPassword(string inputPassword)
        {
            if (!IsMasterPasswordConfigured() || string.IsNullOrWhiteSpace(inputPassword))
                return false;

            byte[]? plainBytes = null;
            byte[]? salt = null;
            byte[]? expectedHash = null;
            byte[]? passwordBytes = null;
            byte[]? actualHash = null;

            try
            {
                byte[] protectedBytes = File.ReadAllBytes(_storageFilePath);
                plainBytes = ProtectedData.Unprotect(
                    protectedBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser
                );

                string payload = Encoding.UTF8.GetString(plainBytes);
                string[] parts = payload.Split(Delimiter);

                if (parts.Length != 3 || !int.TryParse(parts[0], out int iterations))
                    return false;

                salt = Convert.FromBase64String(parts[1]);
                expectedHash = Convert.FromBase64String(parts[2]);
                passwordBytes = Encoding.UTF8.GetBytes(inputPassword);

                actualHash = Rfc2898DeriveBytes.Pbkdf2(
                    passwordBytes,
                    salt,
                    iterations,
                    Algorithm,
                    expectedHash.Length
                );

                return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (plainBytes != null) CryptographicOperations.ZeroMemory(plainBytes);
                if (salt != null) CryptographicOperations.ZeroMemory(salt);
                if (expectedHash != null) CryptographicOperations.ZeroMemory(expectedHash);
                if (passwordBytes != null) CryptographicOperations.ZeroMemory(passwordBytes);
                if (actualHash != null) CryptographicOperations.ZeroMemory(actualHash);
            }
        }

        public bool ChangeMasterPassword(string currentPassword, string newPassword)
        {
            if (!ValidateMasterPassword(currentPassword))
                return false;

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
                return false;

            RegisterMasterPassword(newPassword);
            return true;
        }

        private void SetFileAccessRules(string filePath, bool allowDelete)
        {
            try
            {
                var currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser == null) return;

                string directoryPath = Path.GetDirectoryName(filePath)!;
                var dirInfo = new DirectoryInfo(directoryPath);
                var fileInfo = new FileInfo(filePath);

                if (allowDelete)
                {
                    var dirSecurity = new DirectorySecurity();
                    dirSecurity.SetAccessRuleProtection(false, true);
                    dirSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));
                    dirInfo.SetAccessControl(dirSecurity);

                    var fileSecurity = new FileSecurity();
                    fileSecurity.SetAccessRuleProtection(false, true);
                    fileSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.FullControl,
                        AccessControlType.Allow));
                    fileInfo.SetAccessControl(fileSecurity);
                }
                else
                {
                    var dirSecurity = new DirectorySecurity();
                    dirSecurity.SetAccessRuleProtection(true, false);
                    dirSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.ReadAndExecute | FileSystemRights.Write | FileSystemRights.ChangePermissions,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));
                    dirSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.DeleteSubdirectoriesAndFiles,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Deny));
                    dirInfo.SetAccessControl(dirSecurity);

                    var fileSecurity = new FileSecurity();
                    fileSecurity.SetAccessRuleProtection(true, false);
                    fileSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.ReadData |
                        FileSystemRights.WriteData |
                        FileSystemRights.ReadExtendedAttributes |
                        FileSystemRights.WriteExtendedAttributes |
                        FileSystemRights.ChangePermissions,
                        AccessControlType.Allow));
                    fileSecurity.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.Delete,
                        AccessControlType.Deny));
                    fileInfo.SetAccessControl(fileSecurity);
                }
            }
            catch { }
        }
    }
}