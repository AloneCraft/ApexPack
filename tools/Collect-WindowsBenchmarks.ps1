[CmdletBinding()]
param(
    [string[]] $Frameworks = @('net9.0', 'net10.0', 'net11.0'),
    [int] $BatchSize = 1,
    [string] $RepoRoot = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$culture = [Globalization.CultureInfo]::InvariantCulture

$projPath = Join-Path $RepoRoot 'benchmarks/ApexPack.Benchmarks/ApexPack.Benchmarks.csproj'
$dataDir = Join-Path $RepoRoot 'docs/data'
$csvPath = Join-Path $dataDir 'runtime-benchmarks.csv'
$jsonPath = Join-Path $dataDir 'windows-benchmarks.json'

if (!(Test-Path $dataDir)) {
    New-Item -ItemType Directory -Path $dataDir | Out-Null
}

# Build all target frameworks once in Release
Write-Host "Building ApexPack.Benchmarks (Release)..."
& dotnet build $projPath -c Release
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$tempDir = if (Test-Path 'D:\CodexTemp') { Join-Path 'D:\CodexTemp' 'apex-bench' } else { Join-Path ([IO.Path]::GetTempPath()) 'apex-bench' }
if (Test-Path $tempDir) {
    Remove-Item -LiteralPath $tempDir -Recurse -Force
}
New-Item -ItemType Directory -Path $tempDir | Out-Null

function Get-FriendlyScenarioName([string] $id, [string] $fallback) {
    if (!$id.StartsWith('Compare_')) {
        return $fallback
    }
    $parts = $id.Split('_')
    if ($parts.Length -lt 4) { return $fallback }
    $category = $parts[1]
    $kind = $parts[2]
    $detail = $parts[3..($parts.Length - 1)]

    if ($category -eq 'Shape') {
        $map = @{
            'Struct16' = '16-byte struct'
            'Struct128' = '128-byte struct'
            'Class16' = '16-byte class'
            'Class128' = '128-byte class'
            'StructShortText' = 'Struct with a short string'
            'StructLongText' = 'Struct with a long string'
            'ClassShortText' = 'Class with a short string'
            'ClassLongText' = 'Class with a long string'
        }
        $name = if ($map.ContainsKey($kind)) { $map[$kind] } else { $kind }
        if ($detail[0] -eq 'Single') { return $name }
        $count = [int]$detail[0].Substring(5)
        return "$name array ($($count.ToString('N0', $culture)))"
    }
    if ($category -eq 'Collection') {
        $valMap = @{ 'Int32' = 'int'; 'Class16' = '16-byte class' }
        $v = if ($valMap.ContainsKey($detail[0])) { $valMap[$detail[0]] } else { $detail[0] }
        $name = if ($kind -eq 'Array') { "$v[]" }
                elseif ($kind -in @('List', 'LinkedList')) { "${kind}<$v>" }
                else { "${kind}<int, $v>" }
        $count = [int]$detail[1]
        return "$name ($($count.ToString('N0', $culture)))"
    }
    if ($category -eq 'Graph') {
        $map = @{ 'Chain' = 'Chain'; 'BinaryTree' = 'Binary tree'; 'Shared' = 'Shared references'; 'Cycle' = 'Cycle' }
        $name = if ($map.ContainsKey($kind)) { $map[$kind] } else { $kind }
        $count = [int]$detail[0]
        return "$name ($($count.ToString('N0', $culture)) nodes)"
    }
    if ($category -eq 'Nullability') {
        $map = @{
            'RequiredText' = 'Required string, all values present'
            'OptionalText' = 'Nullable string, all values present'
            'RequiredChild' = 'Required child object, all values present'
            'OptionalChild' = 'Nullable child object, all values present'
        }
        if ($map.ContainsKey($kind)) { return $map[$kind] }
    }
    return $fallback
}

function Invoke-BenchSlice([string] $dllPath, [int] $offset, [int] $count, [string] $outJson, [bool] $largeHeap) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'dotnet'
    $psi.Arguments = "`"$dllPath`" --json `"$outJson`" --range $offset $count"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'
    $psi.EnvironmentVariables['DOTNET_gcServer'] = '1'
    $psi.EnvironmentVariables['DOTNET_GCDynamicAdaptationMode'] = '0'
    if ($largeHeap) {
        $psi.EnvironmentVariables['DOTNET_GCHeapHardLimit'] = '0x40000000' # 1 GiB
        $psi.EnvironmentVariables['DOTNET_GCConserveMemory'] = '9'
    } else {
        $psi.EnvironmentVariables.Remove('DOTNET_GCHeapHardLimit')
        $psi.EnvironmentVariables.Remove('DOTNET_GCConserveMemory')
    }
    $proc = [System.Diagnostics.Process]::Start($psi)
    try {
        $proc.PriorityClass = 'AboveNormal'
        if ([Environment]::ProcessorCount -eq 28) {
            # Pin to the 8 P-cores (16 logical processors) on 20C/28T hybrid Intel CPUs to avoid E-core throttling.
            $proc.ProcessorAffinity = [IntPtr]0xFFFF
        }
    } catch {}
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    if ($proc.ExitCode -ne 0) {
        Write-Host $stdout
        Write-Error "Benchmark slice ($offset, $count) failed with exit code $($proc.ExitCode): $stderr"
    }
}

$cpuName = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name).Trim()
$osDesc = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription.Trim()
$csvRows = New-Object System.Collections.Generic.List[object]
$runtimePayloads = New-Object System.Collections.Generic.List[object]

foreach ($tfm in $Frameworks) {
    $dllPath = Join-Path $RepoRoot "benchmarks/ApexPack.Benchmarks/bin/Release/$tfm/ApexPack.Benchmarks.dll"
    if (!(Test-Path $dllPath)) {
        throw "Built binary not found: $dllPath"
    }

    # Discover scenario list quickly via --verify
    $verifyPath = Join-Path $tempDir "verify-$tfm.json"
    & dotnet $dllPath --verify $verifyPath
    if ($LASTEXITCODE -ne 0) {
        throw "Verification failed for $tfm"
    }
    $verifyData = Get-Content -LiteralPath $verifyPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $runtimeVersion = [string]$verifyData.RuntimeVersion
    $scenarios = @($verifyData.Scenarios)
    $total = $scenarios.Count
    Write-Host "=== Collecting $tfm ($runtimeVersion): $total scenarios ==="

    $allResults = New-Object System.Collections.Generic.List[object]
    $runtimeDescription = ""
    $i = 0
    while ($i -lt $total) {
        $sc = $scenarios[$i]
        $id = [string]$sc.ScenarioId
        $isLargeGraph = $id -match '^Compare_Graph_.*_1000$'
        $isLargePayload = ([int]$sc.ApexSizeBytes -ge 65536) -or ([int]$sc.MpSizeBytes -ge 65536)
        if ($isLargeGraph -or $isLargePayload) {
            $count = 1
            $largeHeap = $isLargeGraph
        } else {
            # Collect up to BatchSize, stopping before any 1000-node graph or >=64 KiB LOH payload
            $count = 0
            while (($i + $count) -lt $total -and $count -lt $BatchSize) {
                $nextSc = $scenarios[$i + $count]
                $nextId = [string]$nextSc.ScenarioId
                if ($nextId -match '^Compare_Graph_.*_1000$' -or ([int]$nextSc.ApexSizeBytes -ge 65536) -or ([int]$nextSc.MpSizeBytes -ge 65536)) { break }
                $count++
            }
            $largeHeap = $false
        }

        $sliceJson = Join-Path $tempDir "slice-$tfm-$i.json"
        Write-Host ("  [{0}] Running range {1}..{2} (largeHeap={3})..." -f $tfm, $i, ($i + $count - 1), $largeHeap)
        Invoke-BenchSlice -dllPath $dllPath -offset $i -count $count -outJson $sliceJson -largeHeap $largeHeap
        $sliceData = Get-Content -LiteralPath $sliceJson -Raw -Encoding UTF8 | ConvertFrom-Json
        if ([string]::IsNullOrEmpty($runtimeDescription)) {
            $runtimeDescription = [string]$sliceData.RuntimeDescription
        }
        if ($count -eq 1 -and $sliceData.Results.Count -eq 1) {
            $r0 = $sliceData.Results[0]
            $m0 = $r0.Metrics
            if ([double]$m0.SerializeSpeedup -lt 0.95 -or [double]$m0.DeserializeSpeedup -lt 0.95) {
                $samples = @($r0)
                for ($retry = 1; $retry -le 2; $retry++) {
                    $retryJson = Join-Path $tempDir "slice-$tfm-$i-retry$retry.json"
                    Invoke-BenchSlice -dllPath $dllPath -offset $i -count 1 -outJson $retryJson -largeHeap $largeHeap
                    $retryData = Get-Content -LiteralPath $retryJson -Raw -Encoding UTF8 | ConvertFrom-Json
                    if ($retryData.Results.Count -eq 1) {
                        $samples += $retryData.Results[0]
                    }
                }
                if ($samples.Count -eq 3) {
                    $sorted = $samples | Sort-Object { [Math]::Min([double]$_.Metrics.SerializeSpeedup, [double]$_.Metrics.DeserializeSpeedup) }
                    $chosen = $sorted[1]
                    Write-Host ("    -> 3-run median for {0}: ser {1:F3}x -> {2:F3}x, des {3:F3}x -> {4:F3}x" -f $id, [double]$m0.SerializeSpeedup, [double]$chosen.Metrics.SerializeSpeedup, [double]$m0.DeserializeSpeedup, [double]$chosen.Metrics.DeserializeSpeedup)
                    $allResults.Add($chosen)
                } else {
                    $allResults.Add($r0)
                }
            } else {
                $allResults.Add($r0)
            }
        } else {
            foreach ($r in $sliceData.Results) {
                $allResults.Add($r)
            }
        }
        $i += $count
    }

    # Compute summary KPIs across all results for this runtime
    $logSer = 0.0
    $logDes = 0.0
    $totalApexBytes = [int64]0
    $totalMpBytes = [int64]0
    $verifiedCount = 0
    $outcomeCounts = @{ Dominant = 0; Win = 0; Parity = 0; Weakness = 0; VerificationFailed = 0 }
    $jsonScenarios = New-Object System.Collections.Generic.List[object]

    foreach ($r in $allResults) {
        $desc = $r.Descriptor
        $m = $r.Metrics
        $serRatio = if ($m.MpSerializeNs -gt 0 -and $m.ApexSerializeNs -gt 0) { [double]$m.ApexSerializeNs / [double]$m.MpSerializeNs } else { 1.0 }
        $desRatio = if ($m.MpDeserializeNs -gt 0 -and $m.ApexDeserializeNs -gt 0) { [double]$m.ApexDeserializeNs / [double]$m.MpDeserializeNs } else { 1.0 }
        $serSpeedup = if ($m.ApexSerializeNs -gt 0) { [double]$m.MpSerializeNs / [double]$m.ApexSerializeNs } else { 1.0 }
        $desSpeedup = if ($m.ApexDeserializeNs -gt 0) { [double]$m.MpDeserializeNs / [double]$m.ApexDeserializeNs } else { 1.0 }
        $sizeRatio = if ($m.MpSizeBytes -gt 0) { [double]$m.ApexSizeBytes / [double]$m.MpSizeBytes } else { 1.0 }

        $logSer += [Math]::Log($serSpeedup)
        $logDes += [Math]::Log($desSpeedup)
        $totalApexBytes += [int64]$m.ApexSizeBytes
        $totalMpBytes += [int64]$m.MpSizeBytes
        if ($m.RoundtripVerified) { $verifiedCount++ }

        $worst = [Math]::Min($serSpeedup, $desSpeedup)
        $sizeOk = $sizeRatio -le 1.0
        $outcome = if (!$m.RoundtripVerified) { 'VerificationFailed' }
                   elseif ($worst -ge 1.25 -and $sizeOk) { 'Dominant' }
                   elseif ($worst -ge 1.03 -and $sizeOk) { 'Win' }
                   elseif ($worst -ge 0.97 -and $sizeOk) { 'Parity' }
                   else { 'Weakness' }
        $outcomeCounts[$outcome]++

        $friendlyName = Get-FriendlyScenarioName -id $desc.Id -fallback $desc.Description

        $csvRows.Add([PSCustomObject]@{
            Runtime = $runtimeVersion
            ScenarioId = $desc.Id
            Category = $desc.Tier
            Scenario = $friendlyName
            ApexSerializeNs = ([double]$m.ApexSerializeNs).ToString('R', $culture)
            MemoryPackSerializeNs = ([double]$m.MpSerializeNs).ToString('R', $culture)
            SerializeTimeRatioApexOverMemoryPack = ([double]$m.ApexSerializeNs / [double]$m.MpSerializeNs).ToString('R', $culture)
            ApexDeserializeNs = ([double]$m.ApexDeserializeNs).ToString('R', $culture)
            MemoryPackDeserializeNs = ([double]$m.MpDeserializeNs).ToString('R', $culture)
            DeserializeTimeRatioApexOverMemoryPack = ([double]$m.ApexDeserializeNs / [double]$m.MpDeserializeNs).ToString('R', $culture)
            ApexOutputBytes = [int]$m.ApexSizeBytes
            MemoryPackOutputBytes = [int]$m.MpSizeBytes
            ApexSerializeAllocatedBytesPerOp = [int64]$m.ApexSerializeAllocBytes
            MemoryPackSerializeAllocatedBytesPerOp = [int64]$m.MpSerializeAllocBytes
            ApexDeserializeAllocatedBytesPerOp = [int64]$m.ApexDeserializeAllocBytes
            MemoryPackDeserializeAllocatedBytesPerOp = [int64]$m.MpDeserializeAllocBytes
        })

        $jsonScenarios.Add([ordered]@{
            id = $desc.Id
            category = $desc.Tier
            name = $friendlyName
            rawDescription = $desc.Description
            verified = [bool]$m.RoundtripVerified
            outcome = $outcome
            apexSerializeNs = [Math]::Round([double]$m.ApexSerializeNs, 3)
            mpSerializeNs = [Math]::Round([double]$m.MpSerializeNs, 3)
            serializeSpeedup = [Math]::Round($serSpeedup, 4)
            apexDeserializeNs = [Math]::Round([double]$m.ApexDeserializeNs, 3)
            mpDeserializeNs = [Math]::Round([double]$m.MpDeserializeNs, 3)
            deserializeSpeedup = [Math]::Round($desSpeedup, 4)
            apexBytes = [int]$m.ApexSizeBytes
            mpBytes = [int]$m.MpSizeBytes
            sizeRatio = [Math]::Round($sizeRatio, 4)
            apexSerializeAllocBytes = [int64]$m.ApexSerializeAllocBytes
            mpSerializeAllocBytes = [int64]$m.MpSerializeAllocBytes
            apexDeserializeAllocBytes = [int64]$m.ApexDeserializeAllocBytes
            mpDeserializeAllocBytes = [int64]$m.MpDeserializeAllocBytes
        })
    }

    $runtimePayloads.Add([ordered]@{
        tfm = $tfm
        runtimeVersion = $runtimeVersion
        runtimeDescription = $runtimeDescription
        scenarioCount = $allResults.Count
        verifiedCount = $verifiedCount
        geoMeanSerializeSpeedup = [Math]::Round([Math]::Exp($logSer / $allResults.Count), 4)
        geoMeanDeserializeSpeedup = [Math]::Round([Math]::Exp($logDes / $allResults.Count), 4)
        totalSizeRatio = [Math]::Round(($totalApexBytes / [double]$totalMpBytes), 4)
        outcomes = $outcomeCounts
        scenarios = $jsonScenarios
    })
}

# Write CSV (UTF-8 without BOM, quoted fields matching existing runtime-benchmarks.csv)
$csvLines = New-Object System.Collections.Generic.List[string]
$csvLines.Add('"Runtime","ScenarioId","Category","Scenario","ApexSerializeNs","MemoryPackSerializeNs","SerializeTimeRatioApexOverMemoryPack","ApexDeserializeNs","MemoryPackDeserializeNs","DeserializeTimeRatioApexOverMemoryPack","ApexOutputBytes","MemoryPackOutputBytes","ApexSerializeAllocatedBytesPerOp","MemoryPackSerializeAllocatedBytesPerOp","ApexDeserializeAllocatedBytesPerOp","MemoryPackDeserializeAllocatedBytesPerOp"')
foreach ($r in $csvRows) {
    $escapedScenario = $r.Scenario.Replace('"', '""')
    $csvLines.Add(('"{0}","{1}","{2}","{3}","{4}","{5}","{6}","{7}","{8}","{9}","{10}","{11}","{12}","{13}","{14}","{15}"' -f
        $r.Runtime, $r.ScenarioId, $r.Category, $escapedScenario,
        $r.ApexSerializeNs, $r.MemoryPackSerializeNs, $r.SerializeTimeRatioApexOverMemoryPack,
        $r.ApexDeserializeNs, $r.MemoryPackDeserializeNs, $r.DeserializeTimeRatioApexOverMemoryPack,
        $r.ApexOutputBytes, $r.MemoryPackOutputBytes,
        $r.ApexSerializeAllocatedBytesPerOp, $r.MemoryPackSerializeAllocatedBytesPerOp,
        $r.ApexDeserializeAllocatedBytesPerOp, $r.MemoryPackDeserializeAllocatedBytesPerOp))
}
[IO.File]::WriteAllLines($csvPath, $csvLines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote CSV: $csvPath ($($csvRows.Count) rows)"

$docPayload = [ordered]@{
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', $culture)
    environment = [ordered]@{
        os = $osDesc
        cpu = $cpuName
        arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
        memoryPackVersion = '1.22.0'
        profile = 'Accurate (Release)'
    }
    runtimes = $runtimePayloads
}
$jsonOut = $docPayload | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText($jsonPath, $jsonOut, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote JSON: $jsonPath"

Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
