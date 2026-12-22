[CmdletBinding()]
param(
    [string[]] $Frameworks = @('net9.0', 'net10.0', 'net11.0'),
    [string] $RepoRoot = '',
    # Regular expression for a trial run on some scenarios. Requires -OutputDirectory to protect the published data.
    [string] $ScenarioFilter = '',
    [string] $OutputDirectory = '',
    # Runs for every scenario, and total runs for scenarios with a small difference. One run is one process.
    [ValidateRange(6, 1000)] [int] $InitialRuns = 6,
    [ValidateRange(6, 1000)] [int] $CloseRuns = 20,
    # Continue an interrupted collection from its saved samples. Refused when the built binaries have changed.
    [switch] $Resume,
    # Collect the T?[] table (element size x null ratio) instead of the main charts. Uses the newest framework only.
    [switch] $NullableArrays
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
# .NET file APIs ignore Set-Location, so resolve relative paths once.
$RepoRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RepoRoot)
if ($OutputDirectory) {
    $OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
}
$culture = [Globalization.CultureInfo]::InvariantCulture
$catalogArgs = @()
$dataName = 'windows-benchmarks'
if ($NullableArrays) {
    if (!$PSBoundParameters.ContainsKey('Frameworks')) { $Frameworks = @('net11.0') }
    $catalogArgs = @('--nullable-arrays')
    $dataName = 'nullable-array-benchmarks'
}
. (Join-Path $PSScriptRoot 'BenchmarkStatistics.ps1')
if ($ScenarioFilter -and !$OutputDirectory) {
    throw 'Use -OutputDirectory together with -ScenarioFilter so that partial results do not replace the published data.'
}

$projPath = Join-Path $RepoRoot 'benchmarks/ApexPack.Benchmarks/ApexPack.Benchmarks.csproj'
$dataDir = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $RepoRoot 'docs/data' }
$csvPath = Join-Path $dataDir 'runtime-benchmarks.csv'
$jsonPath = Join-Path $dataDir "$dataName.json"

if (!(Test-Path $dataDir)) {
    New-Item -ItemType Directory -Path $dataDir | Out-Null
}

# Build all target frameworks once in Release
if (!$Resume) {
    Write-Host "Building ApexPack.Benchmarks (Release)..."
    & dotnet build $projPath -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
}

$tempDir = if (Test-Path 'D:\CodexTemp') { Join-Path 'D:\CodexTemp' "apex-bench$(if ($NullableArrays) { '-nullable' })" } else { Join-Path ([IO.Path]::GetTempPath()) "apex-bench$(if ($NullableArrays) { '-nullable' })" }
if (!$Resume -and (Test-Path $tempDir)) {
    Remove-Item -LiteralPath $tempDir -Recurse -Force
}
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

# Samples from different builds must never share one median.
$buildStampPath = Join-Path $tempDir 'build.txt'
$buildStamp = ($Frameworks | ForEach-Object {
    Get-ChildItem -LiteralPath (Join-Path $RepoRoot "benchmarks/ApexPack.Benchmarks/bin/Release/$_") -Filter '*.dll' | Sort-Object FullName |
        ForEach-Object { "$($_.FullName) $((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)" }
}) -join "`n"
if ($Resume) {
    if (!(Test-Path $buildStampPath) -or [IO.File]::ReadAllText($buildStampPath) -cne $buildStamp) {
        throw 'The built binaries differ from the ones behind the saved samples. Start again without -Resume.'
    }
} else {
    [IO.File]::WriteAllText($buildStampPath, $buildStamp)
}

# Pin to the 8 P-cores (16 logical processors) on 20C/28T hybrid Intel CPUs to avoid E-core throttling.
$pinToPerformanceCores = [Environment]::ProcessorCount -eq 28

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
    $psi.Arguments = "`"$dllPath`" $($catalogArgs -join ' ') --json `"$outJson`" --range $offset $count"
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
    # The child inherits this affinity, so its GC heap count and thread pool see the pinned cores from the start.
    $self = [System.Diagnostics.Process]::GetCurrentProcess()
    $previousAffinity = $self.ProcessorAffinity
    try {
        if ($pinToPerformanceCores) { $self.ProcessorAffinity = [IntPtr]0xFFFF }
        $proc = [System.Diagnostics.Process]::Start($psi)
    } finally {
        $self.ProcessorAffinity = $previousAffinity
    }
    # Read both streams at once. A child that fills an unread pipe would never exit.
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    $stderr = $stderrTask.Result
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
    & dotnet $dllPath @catalogArgs --verify $verifyPath
    if ($LASTEXITCODE -ne 0) {
        throw "Verification failed for $tfm"
    }
    $verifyData = Get-Content -LiteralPath $verifyPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $runtimeVersion = [string]$verifyData.RuntimeVersion
    $scenarios = @($verifyData.Scenarios)
    $total = $scenarios.Count
    Write-Host "=== Collecting $tfm ($runtimeVersion): $total scenarios ==="

    $runtimeDescription = ""
    $selected = @(0..($total - 1) | Where-Object { !$ScenarioFilter -or $scenarios[$_].ScenarioId -match $ScenarioFilter })
    if ($selected.Count -eq 0) { throw "No scenario matches '$ScenarioFilter' on $tfm." }
    $samples = @{}
    foreach ($i in $selected) { $samples[$i] = New-Object System.Collections.Generic.List[object] }

    # Shuffle every run so that a busy period on the machine does not always hit the same scenarios.
    $pending = $selected
    for ($run = 1; $run -le [Math]::Max($InitialRuns, $CloseRuns); $run++) {
        if ($run -eq $InitialRuns + 1) {
            # Ratios within 1.08x and undecided verdicts get the same extra runs whether ApexPack is ahead or behind.
            $pending = @($selected | Where-Object {
                $set = $samples[$_]
                $write = Get-MedianInterval @($set | ForEach-Object { [double]$_.Metrics.SerializeSpeedup })
                $read = Get-MedianInterval @($set | ForEach-Object { [double]$_.Metrics.DeserializeSpeedup })
                [Math]::Min([Math]::Abs([Math]::Log($write.Median)), [Math]::Abs([Math]::Log($read.Median))) -lt [Math]::Log(1.08) -or
                    (Get-SpeedVerdict $write) -eq 'Inconclusive' -or (Get-SpeedVerdict $read) -eq 'Inconclusive'
            })
            Write-Host ("  [{0}] {1} close scenarios continue to {2} runs" -f $tfm, $pending.Count, $CloseRuns)
        }
        if ($pending.Count -eq 0) { break }
        Write-Host ("  [{0}] run {1}: {2} scenarios" -f $tfm, $run, $pending.Count)
        foreach ($i in @($pending | Get-Random -Count $pending.Count -SetSeed $run)) {
            $sampleJson = Join-Path $tempDir "sample-$tfm-$i-$run.json"
            if (!($Resume -and (Test-Path $sampleJson))) {
                $partial = "$sampleJson.partial"
                $largeHeap = [string]$scenarios[$i].ScenarioId -match '^Compare_Graph_.*_1000$'
                Invoke-BenchSlice -dllPath $dllPath -offset $i -count 1 -outJson $partial -largeHeap $largeHeap
                Move-Item -LiteralPath $partial -Destination $sampleJson -Force
            }
            $sample = Get-Content -LiteralPath $sampleJson -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($sample.Results.Count -ne 1 -or $sample.Results[0].Descriptor.Id -ne $scenarios[$i].ScenarioId) {
                throw "Unexpected result in $sampleJson"
            }
            $runtimeDescription = [string]$sample.RuntimeDescription
            $samples[$i].Add($sample.Results[0])
        }
    }

    # Compute summary KPIs across all results for this runtime
    $logSer = 0.0
    $logDes = 0.0
    $totalApexBytes = [int64]0
    $totalMpBytes = [int64]0
    $verifiedCount = 0
    $verdictCounts = [ordered]@{ Faster = 0; Same = 0; Inconclusive = 0; Slower = 0 }
    $jsonScenarios = New-Object System.Collections.Generic.List[object]

    foreach ($i in $selected) {
        $set = $samples[$i]
        $desc = $set[0].Descriptor
        $m = $set[0].Metrics
        # Times are per-library medians. Speedups are medians of same-process ratios, separately for writes and reads.
        $time = @{}
        foreach ($name in 'ApexSerializeNs', 'MpSerializeNs', 'ApexDeserializeNs', 'MpDeserializeNs') {
            $time[$name] = Get-Median @($set | ForEach-Object { [double]$_.Metrics.$name })
        }
        $write = Get-MedianInterval @($set | ForEach-Object { [double]$_.Metrics.SerializeSpeedup })
        $read = Get-MedianInterval @($set | ForEach-Object { [double]$_.Metrics.DeserializeSpeedup })
        $serSpeedup = $write.Median
        $desSpeedup = $read.Median
        $writeVerdict = Get-SpeedVerdict $write
        $readVerdict = Get-SpeedVerdict $read
        $verdictCounts[$writeVerdict]++
        $verdictCounts[$readVerdict]++
        $verified = @($set | Where-Object { !$_.Metrics.RoundtripVerified }).Count -eq 0
        $sizeRatio = if ($m.MpSizeBytes -gt 0) { [double]$m.ApexSizeBytes / [double]$m.MpSizeBytes } else { 1.0 }

        $logSer += [Math]::Log($serSpeedup)
        $logDes += [Math]::Log($desSpeedup)
        $totalApexBytes += [int64]$m.ApexSizeBytes
        $totalMpBytes += [int64]$m.MpSizeBytes
        if ($verified) { $verifiedCount++ }

        $friendlyName = Get-FriendlyScenarioName -id $desc.Id -fallback $desc.Description

        $csvRows.Add([PSCustomObject]@{
            Runtime = $runtimeVersion
            ScenarioId = $desc.Id
            Category = $desc.Tier
            Scenario = $friendlyName
            ApexSerializeNs = $time['ApexSerializeNs'].ToString('R', $culture)
            MemoryPackSerializeNs = $time['MpSerializeNs'].ToString('R', $culture)
            SerializeTimeRatioApexOverMemoryPack = (1 / $serSpeedup).ToString('R', $culture)
            ApexDeserializeNs = $time['ApexDeserializeNs'].ToString('R', $culture)
            MemoryPackDeserializeNs = $time['MpDeserializeNs'].ToString('R', $culture)
            DeserializeTimeRatioApexOverMemoryPack = (1 / $desSpeedup).ToString('R', $culture)
            ApexOutputBytes = [int]$m.ApexSizeBytes
            MemoryPackOutputBytes = [int]$m.MpSizeBytes
            ApexSerializeAllocatedBytesPerOp = [int64]$m.ApexSerializeAllocBytes
            MemoryPackSerializeAllocatedBytesPerOp = [int64]$m.MpSerializeAllocBytes
            ApexDeserializeAllocatedBytesPerOp = [int64]$m.ApexDeserializeAllocBytes
            MemoryPackDeserializeAllocatedBytesPerOp = [int64]$m.MpDeserializeAllocBytes
            Processes = $set.Count
            SerializeSpeedupLow = $write.Low.ToString('R', $culture)
            SerializeSpeedupHigh = $write.High.ToString('R', $culture)
            SerializeVerdict = $writeVerdict
            DeserializeSpeedupLow = $read.Low.ToString('R', $culture)
            DeserializeSpeedupHigh = $read.High.ToString('R', $culture)
            DeserializeVerdict = $readVerdict
        })

        $jsonScenarios.Add([ordered]@{
            id = $desc.Id
            category = $desc.Tier
            name = $friendlyName
            rawDescription = $desc.Description
            verified = $verified
            processes = $set.Count
            apexSerializeNs = [Math]::Round($time['ApexSerializeNs'], 3)
            mpSerializeNs = [Math]::Round($time['MpSerializeNs'], 3)
            serializeSpeedup = [Math]::Round($serSpeedup, 4)
            serializeSpeedupLow = [Math]::Round($write.Low, 4)
            serializeSpeedupHigh = [Math]::Round($write.High, 4)
            serializeVerdict = $writeVerdict
            apexDeserializeNs = [Math]::Round($time['ApexDeserializeNs'], 3)
            mpDeserializeNs = [Math]::Round($time['MpDeserializeNs'], 3)
            deserializeSpeedup = [Math]::Round($desSpeedup, 4)
            deserializeSpeedupLow = [Math]::Round($read.Low, 4)
            deserializeSpeedupHigh = [Math]::Round($read.High, 4)
            deserializeVerdict = $readVerdict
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
        scenarioCount = $selected.Count
        verifiedCount = $verifiedCount
        geoMeanSerializeSpeedup = [Math]::Round([Math]::Exp($logSer / $selected.Count), 4)
        geoMeanDeserializeSpeedup = [Math]::Round([Math]::Exp($logDes / $selected.Count), 4)
        totalSizeRatio = [Math]::Round(($totalApexBytes / [double]$totalMpBytes), 4)
        verdicts = $verdictCounts
        scenarios = $jsonScenarios
    })
}

if (!$NullableArrays) {
    # Write CSV (UTF-8 without BOM, quoted fields matching existing runtime-benchmarks.csv)
    $csvLines = New-Object System.Collections.Generic.List[string]
    $csvLines.Add('"Runtime","ScenarioId","Category","Scenario","ApexSerializeNs","MemoryPackSerializeNs","SerializeTimeRatioApexOverMemoryPack","ApexDeserializeNs","MemoryPackDeserializeNs","DeserializeTimeRatioApexOverMemoryPack","ApexOutputBytes","MemoryPackOutputBytes","ApexSerializeAllocatedBytesPerOp","MemoryPackSerializeAllocatedBytesPerOp","ApexDeserializeAllocatedBytesPerOp","MemoryPackDeserializeAllocatedBytesPerOp","Processes","SerializeSpeedupLow","SerializeSpeedupHigh","SerializeVerdict","DeserializeSpeedupLow","DeserializeSpeedupHigh","DeserializeVerdict"')
    foreach ($r in $csvRows) {
        $escapedScenario = $r.Scenario.Replace('"', '""')
        $csvLines.Add(('"{0}","{1}","{2}","{3}","{4}","{5}","{6}","{7}","{8}","{9}","{10}","{11}","{12}","{13}","{14}","{15}","{16}","{17}","{18}","{19}","{20}","{21}","{22}"' -f
            $r.Runtime, $r.ScenarioId, $r.Category, $escapedScenario,
            $r.ApexSerializeNs, $r.MemoryPackSerializeNs, $r.SerializeTimeRatioApexOverMemoryPack,
            $r.ApexDeserializeNs, $r.MemoryPackDeserializeNs, $r.DeserializeTimeRatioApexOverMemoryPack,
            $r.ApexOutputBytes, $r.MemoryPackOutputBytes,
            $r.ApexSerializeAllocatedBytesPerOp, $r.MemoryPackSerializeAllocatedBytesPerOp,
            $r.ApexDeserializeAllocatedBytesPerOp, $r.MemoryPackDeserializeAllocatedBytesPerOp,
            $r.Processes, $r.SerializeSpeedupLow, $r.SerializeSpeedupHigh, $r.SerializeVerdict,
            $r.DeserializeSpeedupLow, $r.DeserializeSpeedupHigh, $r.DeserializeVerdict))
    }
    [IO.File]::WriteAllLines($csvPath, $csvLines, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Wrote CSV: $csvPath ($($csvRows.Count) rows)"
}

$docPayload = [ordered]@{
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', $culture)
    environment = [ordered]@{
        os = $osDesc
        cpu = $cpuName
        arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
        memoryPackVersion = '1.22.0'
        profile = 'Accurate (Release)'
        initialRuns = $InitialRuns
        closeRuns = $CloseRuns
    }
    runtimes = $runtimePayloads
}
$jsonOut = $docPayload | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText($jsonPath, $jsonOut, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote JSON: $jsonPath"

Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
