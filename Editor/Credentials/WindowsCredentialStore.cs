using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace UnityAgent
{
    /// <summary>
    /// Stores the Anthropic API key in Windows Credential Manager (generic credential,
    /// local-machine persistence, current user only). Nothing is written to disk by us.
    /// </summary>
    public static class WindowsCredentialStore
    {
        public const string DefaultTarget = AssistantPaths.PackageName + "/anthropic-api-key";

        public static bool IsSupported
        {
            get
            {
#if UNITY_EDITOR_WIN
                return true;
#else
                return false;
#endif
            }
        }

        public static bool TryGet(out string key) => TryGet(DefaultTarget, out key);
        public static void Set(string key) => Set(DefaultTarget, key);
        public static void Delete() => Delete(DefaultTarget);
        public static bool HasKey => TryGet(out var k) && !string.IsNullOrEmpty(k);

#if UNITY_EDITOR_WIN
        const int CRED_TYPE_GENERIC = 1;
        const int CRED_PERSIST_LOCAL_MACHINE = 2;
        const int ERROR_NOT_FOUND = 1168;
        const int CRED_MAX_CREDENTIAL_BLOB_SIZE = 5 * 512;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public int Flags;
            public int Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public long LastWritten; // FILETIME
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, int type, int reservedFlag, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL credential, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, int type, int flags);

        [DllImport("advapi32.dll", SetLastError = false)]
        static extern void CredFree(IntPtr buffer);

        public static bool TryGet(string target, out string key)
        {
            key = null;
            if (!CredRead(target, CRED_TYPE_GENERIC, 0, out var ptr))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_NOT_FOUND)
                    AssistantLog.Warn("Credential Manager read failed: " + new Win32Exception(err).Message);
                return false;
            }
            try
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize <= 0) return false;
                var bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                key = Encoding.Unicode.GetString(bytes);
                Array.Clear(bytes, 0, bytes.Length);
                return key.Length > 0;
            }
            finally
            {
                CredFree(ptr);
            }
        }

        public static void Set(string target, string key)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key is empty");
            var bytes = Encoding.Unicode.GetBytes(key);
            if (bytes.Length > CRED_MAX_CREDENTIAL_BLOB_SIZE) throw new ArgumentException("Key is too long");

            var blob = Marshal.AllocHGlobal(bytes.Length);
            var targetPtr = Marshal.StringToHGlobalUni(target);
            var userPtr = Marshal.StringToHGlobalUni(AssistantPaths.DisplayName);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var cred = new CREDENTIAL
                {
                    Type = CRED_TYPE_GENERIC,
                    TargetName = targetPtr,
                    CredentialBlobSize = bytes.Length,
                    CredentialBlob = blob,
                    Persist = CRED_PERSIST_LOCAL_MACHINE,
                    UserName = userPtr,
                };
                if (!CredWrite(ref cred, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't save the key in Windows Credential Manager");
            }
            finally
            {
                // Zero the unmanaged and managed copies of the key.
                for (int i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0);
                Array.Clear(bytes, 0, bytes.Length);
                Marshal.FreeHGlobal(blob);
                Marshal.FreeHGlobal(targetPtr);
                Marshal.FreeHGlobal(userPtr);
            }
        }

        public static void Delete(string target)
        {
            if (!CredDelete(target, CRED_TYPE_GENERIC, 0))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_NOT_FOUND)
                    throw new Win32Exception(err, "Couldn't remove the key from Windows Credential Manager");
            }
        }
#else
        public static bool TryGet(string target, out string key) { key = null; return false; }
        public static void Set(string target, string key) => throw new PlatformNotSupportedException("Windows only for now");
        public static void Delete(string target) { }
#endif
    }
}
