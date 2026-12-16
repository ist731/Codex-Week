# Run in PowerShell 7 on the Windows release machine. The private key never leaves CNG.
[CmdletBinding(DefaultParameterSetName='Sign')]
param(
    [Parameter(Mandatory,ParameterSetName='Initialize')][switch]$Initialize,
    [Parameter(Mandatory,ParameterSetName='Sign')][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$Folder
)
$ErrorActionPreference='Stop'
$keyName='CodexWeek.Release.1'
$public=Join-Path $PSScriptRoot 'Update.cer'
if ($Initialize) {
    if ((Test-Path -LiteralPath $public) -or [System.Security.Cryptography.CngKey]::Exists($keyName)) {
        throw 'A release identity already exists. Refusing to replace it.'
    }
    $options=[System.Security.Cryptography.CngKeyCreationParameters]::new()
    $options.KeyUsage=[System.Security.Cryptography.CngKeyUsages]::Signing
    $options.ExportPolicy=[System.Security.Cryptography.CngExportPolicies]::None
    $options.Parameters.Add([System.Security.Cryptography.CngProperty]::new('Length',[BitConverter]::GetBytes([int]3072),0))
    $key=[System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::Rsa,$keyName,$options)
} else {
    $key=[System.Security.Cryptography.CngKey]::Open($keyName)
}
$rsa=[System.Security.Cryptography.RSACng]::new($key)
$hash=[System.Security.Cryptography.HashAlgorithmName]::SHA256
$padding=[System.Security.Cryptography.RSASignaturePadding]::Pkcs1
try {
    if ($Initialize) {
        $request=[System.Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Codex Week Release Verification',$rsa,$hash,$padding)
        $now=[DateTimeOffset]::UtcNow
        $cert=$request.CreateSelfSigned($now.AddDays(-1),$now.AddYears(30))
        [IO.File]::WriteAllBytes($public,$cert.RawData)
        $Version='0.0.1'
        $target=Join-Path $PSScriptRoot 'test-manifest.txt'
        $digests=@('a','b') | ForEach-Object { [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData([Text.Encoding]::ASCII.GetBytes($_))).ToLowerInvariant() }
    } else {
        $Folder=(Resolve-Path -LiteralPath $Folder).Path
        $target=Join-Path $Folder 'SHA256SUMS.txt'
        $exe=Join-Path $Folder 'CodexWeek.exe'
        if ((Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne "$Version.0") {throw 'Windows version mismatch'}
        $digests=@('CodexWeek.exe','CodexWeek-macOS-universal.zip') | ForEach-Object {
            (Get-FileHash -LiteralPath (Join-Path $Folder $_) -Algorithm SHA256).Hash.ToLowerInvariant()
        }
        $zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $Folder 'CodexWeek-macOS-universal.zip'))
        try {
            $reader=[IO.StreamReader]::new($zip.GetEntry('Codex Week.app/Contents/Info.plist').Open())
            try { $plist=$reader.ReadToEnd() } finally { $reader.Dispose() }
            if (!$plist.Contains("<key>CFBundleShortVersionString</key><string>$Version</string>")) {throw 'macOS version mismatch'}
        } finally { $zip.Dispose() }
    }
    $body="# Codex Week v$Version`n$($digests[0])  CodexWeek.exe`n$($digests[1])  CodexWeek-macOS-universal.zip`n"
    $payload=[Text.Encoding]::ASCII.GetBytes($body)
    $signature=$rsa.SignData($payload,$hash,$padding)
    $certificate=[System.Security.Cryptography.X509Certificates.X509Certificate2]::new($public)
    $verifier=[System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($certificate)
    if (!$verifier.VerifyData($payload,$signature,$hash,$padding)) { throw 'Incorrect release key' }
    [IO.File]::WriteAllText($target,$body+"# signature "+[Convert]::ToBase64String($signature)+"`n",[Text.Encoding]::ASCII)
    Write-Output "Verified signed manifest for $Version"
} finally { $rsa.Dispose(); $key.Dispose() }
