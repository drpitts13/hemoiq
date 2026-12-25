using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace HemoIQ.Services
{
    /// <summary>
    /// The real <see cref="IReauthenticator"/>: the standard Windows credential prompt
    /// (CredUIPromptForWindowsCredentials, showing only the signed-in user's tile), unpacked with
    /// CredUnPackAuthenticationBuffer and verified with LogonUser. The verified account must be the
    /// Windows user running HemoIQ (same security identifier) and the session's login.
    /// <para>
    /// The password exists only in unmanaged memory for the duration of the call: it is never a
    /// managed string, never stored, logged or audited, and every buffer that held it (the packed
    /// credential from the prompt and the unpacked password) is zeroed before it is freed.
    /// </para>
    /// </summary>
    public sealed class WindowsReauthenticator : IReauthenticator
    {
        private const int CREDUIWIN_ENUMERATE_CURRENT_USER = 0x200;
        private const int CRED_PACK_PROTECTED_CREDENTIALS = 0x1;
        private const int ERROR_SUCCESS = 0;
        private const int ERROR_CANCELLED = 1223;
        private const int ERROR_LOGON_FAILURE = 1326;
        private const int ERROR_LOGON_TYPE_NOT_GRANTED = 1385;
        private const int LOGON32_LOGON_INTERACTIVE = 2;
        private const int LOGON32_LOGON_NETWORK = 3;
        private const int LOGON32_PROVIDER_DEFAULT = 0;

        // Sizes in characters (CREDUI_MAX_USERNAME_LENGTH, CREDUI_MAX_DOMAIN_TARGET_LENGTH, CREDUI_MAX_PASSWORD_LENGTH + 1).
        private const int UserChars = 514;
        private const int DomainChars = 338;
        private const int PasswordChars = 513;

        public ReauthResult Prompt(string expectedLogin, string caption, string message)
        {
            using var current = WindowsIdentity.GetCurrent();
            if (!ReauthenticationGate.SameAccount(Environment.UserName, expectedLogin))
                return new ReauthResult(ReauthOutcome.WrongUser, Environment.UserName,
                    "the session login is not the Windows user running HemoIQ");

            var info = new CREDUI_INFO
            {
                cbSize = Marshal.SizeOf<CREDUI_INFO>(),
                hwndParent = OwnerWindow(),
                pszCaptionText = caption,
                pszMessageText = message,
            };
            uint authPackage = 0;
            var outBuffer = IntPtr.Zero;
            uint outSize = 0;
            var user = IntPtr.Zero;
            var domain = IntPtr.Zero;
            var password = IntPtr.Zero;
            try
            {
                var rc = CredUIPromptForWindowsCredentials(ref info, 0, ref authPackage, IntPtr.Zero, 0,
                    out outBuffer, out outSize, IntPtr.Zero, CREDUIWIN_ENUMERATE_CURRENT_USER);
                if (rc == ERROR_CANCELLED) return new ReauthResult(ReauthOutcome.Cancelled);
                if (rc != ERROR_SUCCESS) return new ReauthResult(ReauthOutcome.Unavailable, Detail: $"credential prompt error {rc}");

                user = AllocZeroed(UserChars);
                domain = AllocZeroed(DomainChars);
                password = AllocZeroed(PasswordChars);
                int userLen = UserChars, domainLen = DomainChars, passwordLen = PasswordChars;
                if (!CredUnPackAuthenticationBuffer(CRED_PACK_PROTECTED_CREDENTIALS, outBuffer, outSize,
                        user, ref userLen, domain, ref domainLen, password, ref passwordLen))
                {
                    userLen = UserChars; domainLen = DomainChars; passwordLen = PasswordChars;
                    if (!CredUnPackAuthenticationBuffer(0, outBuffer, outSize,
                            user, ref userLen, domain, ref domainLen, password, ref passwordLen))
                        return new ReauthResult(ReauthOutcome.Unavailable,
                            Detail: $"could not read the credential (error {Marshal.GetLastWin32Error()}); use the password, not a PIN or card");
                }

                var userName = Marshal.PtrToStringUni(user) ?? "";
                var domainName = Marshal.PtrToStringUni(domain);
                if (string.IsNullOrEmpty(domainName) && userName.Contains('\\', StringComparison.Ordinal))
                {
                    var slash = userName.IndexOf('\\', StringComparison.Ordinal);
                    domainName = userName[..slash];
                    userName = userName[(slash + 1)..];
                }
                var account = string.IsNullOrEmpty(domainName) ? userName : $"{domainName}\\{userName}";

                var domainArg = string.IsNullOrEmpty(domainName) ? null : domainName;
                var ok = LogonUser(userName, domainArg, password, LOGON32_LOGON_NETWORK, LOGON32_PROVIDER_DEFAULT, out var token);
                var error = ok ? ERROR_SUCCESS : Marshal.GetLastWin32Error();
                if (!ok && error == ERROR_LOGON_TYPE_NOT_GRANTED)
                {
                    ok = LogonUser(userName, domainArg, password, LOGON32_LOGON_INTERACTIVE, LOGON32_PROVIDER_DEFAULT, out token);
                    error = ok ? ERROR_SUCCESS : Marshal.GetLastWin32Error();
                }
                if (!ok)
                    return error == ERROR_LOGON_FAILURE
                        ? new ReauthResult(ReauthOutcome.WrongPassword, account)
                        : new ReauthResult(ReauthOutcome.WrongPassword, account, $"Windows error {error}");
                try
                {
                    using var verified = new WindowsIdentity(token);
                    return verified.User != null && verified.User == current.User
                        ? new ReauthResult(ReauthOutcome.Verified, expectedLogin)
                        : new ReauthResult(ReauthOutcome.WrongUser, account);
                }
                finally
                {
                    _ = CloseHandle(token);
                }
            }
            finally
            {
                FreeZeroed(password, PasswordChars * 2);
                FreeZeroed(user, UserChars * 2);
                FreeZeroed(domain, DomainChars * 2);
                if (outBuffer != IntPtr.Zero)
                {
                    Zero(outBuffer, checked((int)outSize));
                    Marshal.FreeCoTaskMem(outBuffer);
                }
            }
        }

        private static IntPtr OwnerWindow()
        {
            var app = System.Windows.Application.Current;
            if (app == null) return IntPtr.Zero;
            var window = app.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
            return window == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(window).Handle;
        }

        private static IntPtr AllocZeroed(int chars)
        {
            var p = Marshal.AllocHGlobal(chars * 2);
            Zero(p, chars * 2);
            return p;
        }

        private static void FreeZeroed(IntPtr p, int bytes)
        {
            if (p == IntPtr.Zero) return;
            Zero(p, bytes);
            Marshal.FreeHGlobal(p);
        }

        private static void Zero(IntPtr p, int bytes)
        {
            if (p == IntPtr.Zero || bytes <= 0) return;
            Marshal.Copy(new byte[bytes], 0, p, bytes);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDUI_INFO
        {
            public int cbSize;
            public IntPtr hwndParent;
            public string pszMessageText;
            public string pszCaptionText;
            public IntPtr hbmBanner;
        }

        [DllImport("credui.dll", EntryPoint = "CredUIPromptForWindowsCredentialsW", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int CredUIPromptForWindowsCredentials(ref CREDUI_INFO pUiInfo, int dwAuthError,
            ref uint pulAuthPackage, IntPtr pvInAuthBuffer, uint ulInAuthBufferSize,
            out IntPtr ppvOutAuthBuffer, out uint pulOutAuthBufferSize, IntPtr pfSave, int dwFlags);

        [DllImport("credui.dll", EntryPoint = "CredUnPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredUnPackAuthenticationBuffer(int dwFlags, IntPtr pAuthBuffer, uint cbAuthBuffer,
            IntPtr pszUserName, ref int pcchMaxUserName, IntPtr pszDomainName, ref int pcchMaxDomainName,
            IntPtr pszPassword, ref int pcchMaxPassword);

        [DllImport("advapi32.dll", EntryPoint = "LogonUserW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LogonUser(string lpszUsername, string? lpszDomain, IntPtr lpszPassword,
            int dwLogonType, int dwLogonProvider, out IntPtr phToken);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
