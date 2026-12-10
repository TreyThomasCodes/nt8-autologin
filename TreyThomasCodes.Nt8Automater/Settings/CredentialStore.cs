/*
 * SPDX-FileCopyrightText: © 2026 Trey Thomas <trey@treythomas.codes>
 *
 * SPDX-License-Identifier: MPL-2.0
 */

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TreyThomasCodes.Nt8Automater.Settings;

public sealed record NinjaTraderCredentials(string UserName, string Password);

/// <summary>
/// Stores the NinjaTrader login in Windows Credential Manager (a "generic credential"),
/// encrypted by Windows for the current user. Visible under Control Panel → Credential Manager.
/// </summary>
public static class CredentialStore
{
    const string Target = "NT8Automater/NinjaTrader";
    const uint CRED_TYPE_GENERIC = 1;
    const uint CRED_PERSIST_LOCAL_MACHINE = 2;
    const int ERROR_NOT_FOUND = 1168;

    public static NinjaTraderCredentials? Read()
    {
        if (!CredRead(Target, CRED_TYPE_GENERIC, 0, out var ptr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ERROR_NOT_FOUND)
                return null;
            throw new Win32Exception(err);
        }

        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            var password = cred.CredentialBlob == IntPtr.Zero
                ? ""
                : Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / sizeof(char));
            return new NinjaTraderCredentials(cred.UserName ?? "", password);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public static void Write(NinjaTraderCredentials credentials)
    {
        var blob = Marshal.StringToCoTaskMemUni(credentials.Password);
        try
        {
            var cred = new CREDENTIAL
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = Target,
                Comment = "NinjaTrader login used by NT8 Automater",
                CredentialBlob = blob,
                CredentialBlobSize = (uint)(credentials.Password.Length * sizeof(char)),
                Persist = CRED_PERSIST_LOCAL_MACHINE,
                UserName = credentials.UserName,
            };
            if (!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredRead(string target, uint type, uint reservedFlag, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr buffer);
}
