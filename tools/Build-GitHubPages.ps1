[CmdletBinding()]
param(
    [string] $RepoRoot = '',
    [string] $WasmFramework = 'net10.0-browserwasm',
    [string] $DocfxPath = 'docfx',
    [switch] $SkipDocfxMetadata
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}

$docsDir = Join-Path $RepoRoot 'docs'
$docfxJson = Join-Path $docsDir 'docfx.json'
$siteDir = Join-Path $docsDir '_site'
$demoDir = Join-Path $siteDir 'demo'
$guiProj = Join-Path $RepoRoot 'benchmarks/ApexPack.BenchmarkGui/ApexPack.BenchmarkGui.csproj'

# 「しくみを見る」の図の計算が、本物の ApexPack と同じ結果かを先に確かめる。
& node (Join-Path $RepoRoot 'tools/check-lessons.mjs')
if ($LASTEXITCODE -ne 0) { throw "check-lessons.mjs failed ($LASTEXITCODE)" }

if (!$SkipDocfxMetadata) {
    $apiDir = Join-Path $docsDir 'api'
    if (Test-Path $apiDir) {
        Get-ChildItem -Path $apiDir -Filter '*.yml' -File | Remove-Item -Force
        $apiManifest = Join-Path $apiDir '.manifest'
        if (Test-Path $apiManifest) { Remove-Item -LiteralPath $apiManifest -Force }
    }
    Write-Host "Running docfx metadata..."
    & $DocfxPath metadata $docfxJson
    if ($LASTEXITCODE -ne 0) { throw "docfx metadata failed ($LASTEXITCODE)" }
}

if (Test-Path $siteDir) {
    Remove-Item -LiteralPath $siteDir -Recurse -Force
}

Write-Host "Running docfx build..."
& $DocfxPath build $docfxJson --warningsAsErrors
if ($LASTEXITCODE -ne 0) { throw "docfx build failed ($LASTEXITCODE)" }

$pubTemp = if (Test-Path 'D:\CodexTemp') { Join-Path 'D:\CodexTemp' 'wasm-pages-pub' } else { Join-Path ([IO.Path]::GetTempPath()) 'wasm-pages-pub' }
if (Test-Path $pubTemp) {
    Remove-Item -LiteralPath $pubTemp -Recurse -Force
}

Write-Host "Publishing ApexPack.BenchmarkGui ($WasmFramework)..."
& dotnet publish $guiProj -c Release -f $WasmFramework -o $pubTemp
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$wwwroot = Join-Path $pubTemp 'wwwroot'
if (!(Test-Path $wwwroot)) {
    throw "Published wwwroot not found at: $wwwroot"
}

if (Test-Path $demoDir) {
    Remove-Item -LiteralPath $demoDir -Recurse -Force
}
New-Item -ItemType Directory -Path $demoDir | Out-Null
Copy-Item -Path (Join-Path $wwwroot '*') -Destination $demoDir -Recurse -Force

# Rewrite root-relative paths in demo/index.html and demo/uno-config.js so /demo/ works under any GitHub Pages subpath.
$demoIndex = Join-Path $demoDir 'index.html'
$indexHtml = [IO.File]::ReadAllText($demoIndex)
$trailingSlashGuard = "<script>if (!location.pathname.endsWith('/') && !location.pathname.endsWith('.html')) { location.replace(location.pathname + '/' + location.search + location.hash); }</script>"
$indexHtml = $indexHtml.Replace('<head>', "<head>`n    $trailingSlashGuard")
$indexHtml = $indexHtml.Replace('href="/package_', 'href="./package_')
$indexHtml = $indexHtml.Replace('src="/package_', 'src="./package_')
$indexHtml = $indexHtml.Replace('href="/_framework/', 'href="./_framework/')
$indexHtml = $indexHtml.Replace('src="/_framework/', 'src="./_framework/')
$indexHtml = $indexHtml.Replace('href="/uno-config.js"', 'href="./uno-config.js"')
[IO.File]::WriteAllText($demoIndex, $indexHtml, (New-Object System.Text.UTF8Encoding($false)))

$unoConfigPath = Join-Path $demoDir 'uno-config.js'
if (Test-Path $unoConfigPath) {
    $unoConfig = [IO.File]::ReadAllText($unoConfigPath)
    $unoConfig = $unoConfig.Replace('"/package_', '"./package_')
    $unoConfig = $unoConfig.Replace('["UNO_BOOTSTRAP_WEBAPP_BASE_PATH"] = "/"', '["UNO_BOOTSTRAP_WEBAPP_BASE_PATH"] = "./"')
    [IO.File]::WriteAllText($unoConfigPath, $unoConfig, (New-Object System.Text.UTF8Encoding($false)))
}

# Stamp page update timestamp (JST) into index.html and all DocFX-built HTML pages.
$jstZone = $null
foreach ($tzId in @('Tokyo Standard Time', 'Asia/Tokyo')) {
    try { $jstZone = [TimeZoneInfo]::FindSystemTimeZoneById($tzId); break } catch {}
}
$updatedStamp = if ($null -ne $jstZone) {
    [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $jstZone).ToString('yyyy-MM-dd HH:mm') + ' JST'
} else {
    [DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm') + ' UTC'
}

$rootIndex = Join-Path $siteDir 'index.html'
if (Test-Path $rootIndex) {
    $rootHtml = [IO.File]::ReadAllText($rootIndex)
    $rootHtml = $rootHtml.Replace('__PAGE_UPDATED_AT__', $updatedStamp)
    [IO.File]::WriteAllText($rootIndex, $rootHtml, (New-Object System.Text.UTF8Encoding($false)))
}

$docHtmlFiles = Get-ChildItem -Path $siteDir -Filter '*.html' -Recurse -File | Where-Object {
    $_.FullName -ne $rootIndex -and !$_.FullName.StartsWith($demoDir, [StringComparison]::OrdinalIgnoreCase)
}
foreach ($htmlFile in $docHtmlFiles) {
    $html = [IO.File]::ReadAllText($htmlFile.FullName)
    if ($html.Contains('</footer>') -and !$html.Contains('page-updated-stamp')) {
        $stampHtml = "<div class=`"page-updated-stamp`" style=`"margin-top:4px;opacity:0.75;font-size:0.85em;`">ページ更新日時: $updatedStamp</div></footer>"
        $html = $html.Replace('</footer>', $stampHtml)
        [IO.File]::WriteAllText($htmlFile.FullName, $html, (New-Object System.Text.UTF8Encoding($false)))
    }
}

# Disable Jekyll on GitHub Pages so _site/_framework and _site/demo/_framework are served.
[IO.File]::WriteAllText((Join-Path $siteDir '.nojekyll'), '', (New-Object System.Text.UTF8Encoding($false)))

Remove-Item -LiteralPath $pubTemp -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "GitHub Pages site built at: $siteDir"
