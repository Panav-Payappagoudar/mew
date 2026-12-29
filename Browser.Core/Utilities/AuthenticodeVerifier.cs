using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Browser.Core.Utilities;

public enum SignatureTrustStatus
{
    Trusted,
    Unsigned,
    UntrustedOrTampered
}

public sealed record SignatureVerificationResult(
    SignatureTrustStatus Status,
    int Win32ErrorCode,
    string Summary);

public static class AuthenticodeVerifier
{
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_WHOLECHAIN = 1;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_VERIFY = 1;
    private const uint WTD_STATEACTION_CLOSE = 2;
    private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);

    private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static SignatureVerificationResult VerifyFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new SignatureVerificationResult(
                SignatureTrustStatus.UntrustedOrTampered,
                unchecked((int)0x80070002),
                "Package file not found.");
        }

        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(filePath),
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero
        };

        IntPtr fileInfoPtr = IntPtr.Zero;
        IntPtr guidPtr = IntPtr.Zero;
        try
        {
            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            guidPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<Guid>());
            Marshal.StructureToPtr(WINTRUST_ACTION_GENERIC_VERIFY_V2, guidPtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = fileInfoPtr,
                dwStateAction = WTD_STATEACTION_VERIFY
            };

            int result = WinVerifyTrust(IntPtr.Zero, guidPtr, ref data);

            data.dwStateAction = WTD_STATEACTION_CLOSE;
            WinVerifyTrust(IntPtr.Zero, guidPtr, ref data);

            if (result == 0)
            {
                return new SignatureVerificationResult(
                    SignatureTrustStatus.Trusted,
                    0,
                    "Trusted Authenticode publisher signature verified.");
            }

            if (result == TRUST_E_NOSIGNATURE)
            {
                return new SignatureVerificationResult(
                    SignatureTrustStatus.Unsigned,
                    result,
                    "Unsigned build (no Authenticode signature embedded).");
            }

            return new SignatureVerificationResult(
                SignatureTrustStatus.UntrustedOrTampered,
                result,
                $"Untrusted or tampered signature (0x{result:X8}).");
        }
        finally
        {
            if (fileInfo.pcwszFilePath != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
            if (guidPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(guidPtr);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(
        IntPtr hwnd,
        IntPtr pgActionID,
        ref WINTRUST_DATA pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
