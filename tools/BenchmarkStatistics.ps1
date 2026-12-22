# Statistics and verdicts for benchmark collection. Dot-sourced by Collect-WindowsBenchmarks.ps1.
# Verdicts use the same limits whether ApexPack is ahead or behind. Never re-measure or relax only one side.

# Differences smaller than this ratio are never called faster or slower.
$BenchmarkSameLimit = 1.03

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $n = $sorted.Count
    if ($n -eq 0) { throw 'A median needs at least one value.' }
    if ($n % 2 -eq 1) { return [double]$sorted[($n - 1) / 2] }
    return ([double]$sorted[$n / 2 - 1] + [double]$sorted[$n / 2]) / 2
}

# The median and a confidence interval of at least 95% for it, taken from ranks (sign test) without assuming a distribution.
function Get-MedianInterval([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $n = $sorted.Count
    if ($n -lt 6) { throw 'A 95% interval for the median needs at least 6 values.' }
    $probability = [Math]::Pow(0.5, $n)
    $tail = $probability
    $skip = 0
    while ($true) {
        $next = $probability * ($n - $skip) / ($skip + 1)
        if (2 * ($tail + $next) -gt 0.05) { break }
        $probability = $next
        $tail += $next
        $skip++
    }
    return [PSCustomObject]@{
        Median = Get-Median $values
        Low = [double]$sorted[$skip]
        High = [double]$sorted[$n - 1 - $skip]
    }
}

# Ratios are MemoryPack time / ApexPack time, so values above 1 mean that ApexPack is faster.
function Get-SpeedVerdict($interval) {
    if ($interval.Low -gt 1 -and $interval.Median -ge $BenchmarkSameLimit) { return 'Faster' }
    if ($interval.High -lt 1 -and $interval.Median -le 1 / $BenchmarkSameLimit) { return 'Slower' }
    if ($interval.Low -ge 1 / $BenchmarkSameLimit -and $interval.High -le $BenchmarkSameLimit) { return 'Same' }
    return 'Inconclusive'
}
