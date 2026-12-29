using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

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
    string Summary,
    string? SignerSubject = null,
    string? CertSha256Thumbprint = null);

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

    public static SignatureVerificationResult VerifyFile(
        string filePath,
        string? expectedPublisherSubjectSubstring = null,
        string? expectedCertSha256Thumbprint = null)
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
            string? signerSubject = null;
            string? thumbprint = null;

            if (result == 0 && data.hWVTStateData != IntPtr.Zero)
            {
                (signerSubject, thumbprint) = ExtractLeafCertificateInfo(data.hWVTStateData);
            }

            data.dwStateAction = WTD_STATEACTION_CLOSE;
            WinVerifyTrust(IntPtr.Zero, guidPtr, ref data);

            if (result == TRUST_E_NOSIGNATURE)
            {
                return new SignatureVerificationResult(
                    SignatureTrustStatus.Unsigned,
                    result,
                    "Unsigned build (no Authenticode signature embedded).");
            }

            if (result != 0)
            {
                return new SignatureVerificationResult(
                    SignatureTrustStatus.UntrustedOrTampered,
                    result,
                    $"Untrusted or tampered signature (0x{result:X8}).");
            }

            if (!string.IsNullOrWhiteSpace(expectedCertSha256Thumbprint))
            {
                var expectedClean = expectedCertSha256Thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
                if (string.IsNullOrWhiteSpace(thumbprint) ||
                    !string.Equals(thumbprint, expectedClean, StringComparison.OrdinalIgnoreCase))
                {
                    return new SignatureVerificationResult(
                        SignatureTrustStatus.UntrustedOrTampered,
                        unchecked((int)0x800B0109),
                        $"Signing certificate thumbprint mismatch (got {thumbprint ?? "none"}).",
                        signerSubject,
                        thumbprint);
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedPublisherSubjectSubstring))
            {
                if (string.IsNullOrWhiteSpace(signerSubject) ||
                    !signerSubject.Contains(expectedPublisherSubjectSubstring.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return new SignatureVerificationResult(
                        SignatureTrustStatus.UntrustedOrTampered,
                        unchecked((int)0x800B0109),
                        $"Unexpected Authenticode publisher: {signerSubject ?? "Unknown"}.",
                        signerSubject,
                        thumbprint);
                }
            }

            return new SignatureVerificationResult(
                SignatureTrustStatus.Trusted,
                0,
                $"Trusted Authenticode publisher verified: {signerSubject ?? "Verified"}",
                signerSubject,
                thumbprint);
        }
        finally
        {
            if (fileInfo.pcwszFilePath != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
            if (guidPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(guidPtr);
        }
    }

    private static (string? Subject, string? Sha256Thumbprint) ExtractLeafCertificateInfo(IntPtr hWVTStateData)
    {
        try
        {
            var provData = WTHelperProvDataFromStateData(hWVTStateData);
            if (provData == IntPtr.Zero) return (null, null);

            var provSigner = WTHelperGetProvSignerFromChain(provData, 0, false, 0);
            if (provSigner == IntPtr.Zero) return (null, null);

            var provCertPtr = WTHelperGetProvCertFromChain(provSigner, 0);
            if (provCertPtr == IntPtr.Zero) return (null, null);

            var provCert = Marshal.PtrToStructure<CRYPT_PROVIDER_CERT>(provCertPtr);
            if (provCert.pCert == IntPtr.Zero) return (null, null);

            var ctx = Marshal.PtrToStructure<CERT_CONTEXT>(provCert.pCert);
            if (ctx.pbCertEncoded == IntPtr.Zero || ctx.cbCertEncoded <= 0) return (null, null);

            var rawDer = new byte[ctx.cbCertEncoded];
            Marshal.Copy(ctx.pbCertEncoded, rawDer, 0, rawDer.Length);

            using var x509 = X509CertificateLoader.LoadCertificate(rawDer);
            var thumb = Convert.ToHexString(SHA256.HashData(rawDer)).ToLowerInvariant();
            return (x509.Subject, thumb);
        }
        catch
        {
            return (null, null);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(
        IntPtr hwnd,
        IntPtr pgActionID,
        ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(
        IntPtr pProvData,
        uint idxSigner,
        [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner,
        uint idxCounterSigner);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(
        IntPtr pSgnr,
        uint idxCert);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct CRYPT_PROVIDER_CERT
    {
        public uint cbStruct;
        public IntPtr pCert;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fCommercial;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fTrustedRoot;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fSelfSigned;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fTestCert;
        public uint dwRevokedReason;
        public uint dwConfidence;
        public uint dwError;
        public IntPtr pTrustListContext;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fTrustListSignerCert;
        public IntPtr pCtlContext;
        public uint dwCtlError;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIsCyclic;
        public IntPtr pChainElement;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CERT_CONTEXT
    {
        public uint dwCertEncodingType;
        public IntPtr pbCertEncoded;
        public int cbCertEncoded;
        public IntPtr pCertInfo;
        public IntPtr hCertStore;
    }
}
