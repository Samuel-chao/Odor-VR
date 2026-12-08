param([switch]$Reveal)

$ErrorActionPreference = 'Stop'
$tablePath = Join-Path $PSScriptRoot 'PilotAllocation.csv'
$localRoot = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$keyDirectory = Join-Path $localRoot 'OdorStudy/M3a/allocation'
$keyPath = Join-Path $keyDirectory 'PilotGroupKey.dpapi'
$encoding = [System.Text.UTF8Encoding]::new($false)
$entropy = $encoding.GetBytes('OdorStudy/M3a/PilotAllocation/v1')
$scope = [System.Security.Cryptography.DataProtectionScope]::CurrentUser

if ($Reveal) {
    $protected = [IO.File]::ReadAllBytes($keyPath)
    $bytes = [System.Security.Cryptography.ProtectedData]::Unprotect($protected, $entropy, $scope)
    try {
        $key = $encoding.GetString($bytes) | ConvertFrom-Json
        if ((Get-FileHash -LiteralPath $tablePath).Hash -ne $key.tableSha256) {
            throw 'The current coded table does not match the encrypted key.'
        }
        $key.mapping | Format-Table bottleCode,retrievalGroup
    }
    finally {
        [Array]::Clear($bytes, 0, $bytes.Length)
    }
    return
}

if ((Test-Path -LiteralPath $tablePath) -or (Test-Path -LiteralPath $keyPath)) {
    throw 'An allocation table or encrypted key exists. Keep the pair and use -Reveal only on the authorized account.'
}

function Shuffle-Codes([string[]]$Items, [Random]$Schedule) {
    $result = [string[]]$Items.Clone()
    for ($i = $result.Length - 1; $i -gt 0; $i--) {
        $j = if ($null -eq $Schedule) {
            [System.Security.Cryptography.RandomNumberGenerator]::GetInt32($i + 1)
        } else {
            $Schedule.Next($i + 1)
        }
        $saved = $result[$i]
        $result[$i] = $result[$j]
        $result[$j] = $saved
    }
    return $result
}

$codes = @('B27', 'B54', 'B81')
$identities = @(Shuffle-Codes @('PEA', 'GDL', 'AIR') $null)
$seed = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32([int]::MaxValue)
$schedule = [Random]::new($seed)
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('participantId,bottleCode,version')
for ($block = 0; $block -lt 4; $block++) {
    $order = @(Shuffle-Codes $codes $schedule)
    for ($index = 0; $index -lt $order.Length; $index++) {
        $id = 'P{0:000}' -f (1 + 3 * $block + $index)
        $lines.Add("$id,$($order[$index]),A")
    }
}

$csv = $encoding.GetBytes(($lines -join "`r`n") + "`r`n")
$key = @{
    tableSha256 = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($csv))
    generatedUtc = [DateTime]::UtcNow.ToString('o')
    scheduleSeed = $seed
    runtime = [Environment]::Version.ToString()
    mapping = @(for ($i = 0; $i -lt $codes.Length; $i++) {
        @{ bottleCode = $codes[$i]; retrievalGroup = $identities[$i] }
    })
}
$secret = $encoding.GetBytes(($key | ConvertTo-Json -Depth 4))
try {
    $ciphertext = [System.Security.Cryptography.ProtectedData]::Protect($secret, $entropy, $scope)
}
finally {
    [Array]::Clear($secret, 0, $secret.Length)
}

[void][IO.Directory]::CreateDirectory($keyDirectory)
$keyStream = [IO.File]::Open($keyPath, [IO.FileMode]::CreateNew)
try {
    $keyStream.Write($ciphertext, 0, $ciphertext.Length)
}
finally {
    $keyStream.Dispose()
}

$tableStream = [IO.File]::Open($tablePath, [IO.FileMode]::CreateNew)
try {
    $tableStream.Write($csv, 0, $csv.Length)
}
finally {
    $tableStream.Dispose()
}
Write-Output 'Created 12 coded A assignments in four balanced blocks and encrypted the private key.'
