[CmdletBinding()]
param(
    [string] $SiteDir = '',
    [int] $Port = 5055,
    [switch] $OpenBrowser
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrEmpty($SiteDir)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $SiteDir = Join-Path $repoRoot 'docs/_site'
}
$SiteDir = [IO.Path]::GetFullPath($SiteDir)
if (!(Test-Path $SiteDir)) {
    throw "Static site directory not found: $SiteDir. Run tools/Build-GitHubPages.ps1 first."
}

$mimeTypes = @{
    '.html' = 'text/html; charset=utf-8'
    '.htm'  = 'text/html; charset=utf-8'
    '.css'  = 'text/css; charset=utf-8'
    '.js'   = 'application/javascript; charset=utf-8'
    '.mjs'  = 'application/javascript; charset=utf-8'
    '.json' = 'application/json; charset=utf-8'
    '.wasm' = 'application/wasm'
    '.svg'  = 'image/svg+xml'
    '.png'  = 'image/png'
    '.jpg'  = 'image/jpeg'
    '.ico'  = 'image/x-icon'
    '.csv'  = 'text/csv; charset=utf-8'
    '.txt'  = 'text/plain; charset=utf-8'
    '.dat'  = 'application/octet-stream'
    '.blat' = 'application/octet-stream'
    '.dll'  = 'application/octet-stream'
    '.clr'  = 'application/octet-stream'
    '.pdb'  = 'application/octet-stream'
    '.woff' = 'font/woff'
    '.woff2'= 'font/woff2'
    '.ttf'  = 'font/ttf'
}

$prefix = "http://localhost:$Port/"
$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add($prefix)
$listener.Start()

Write-Host "Serving static GitHub Pages site from: $SiteDir"
Write-Host "App url: $prefix"
Write-Host "  Home   : $prefix"
Write-Host "  WASM   : ${prefix}demo/"
Write-Host "Press Ctrl+C to stop."

if ($OpenBrowser) {
    Start-Process $prefix
}

try {
    while ($listener.IsListening) {
        $ctx = $listener.GetContext()
        try {
            $rawPath = $ctx.Request.Url.AbsolutePath
            $relPath = [Uri]::UnescapeDataString($rawPath).TrimStart('/')
            if ([string]::IsNullOrEmpty($relPath)) {
                $relPath = 'index.html'
            }
            $candidate = [IO.Path]::GetFullPath((Join-Path $SiteDir $relPath))
            if (!$candidate.StartsWith($SiteDir, [StringComparison]::OrdinalIgnoreCase)) {
                $ctx.Response.StatusCode = 403
                $ctx.Response.Close()
                continue
            }
            if ((Test-Path $candidate -PathType Container)) {
                $candidate = Join-Path $candidate 'index.html'
            }
            if (!(Test-Path $candidate -PathType Leaf)) {
                $ctx.Response.StatusCode = 404
                $bytes = [Text.Encoding]::UTF8.GetBytes("404 Not Found: $rawPath")
                $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                $ctx.Response.Close()
                continue
            }

            $ext = [IO.Path]::GetExtension($candidate).ToLowerInvariant()
            $ctx.Response.ContentType = if ($mimeTypes.ContainsKey($ext)) { $mimeTypes[$ext] } else { 'application/octet-stream' }
            $ctx.Response.Headers['Cache-Control'] = 'no-cache'
            $data = [IO.File]::ReadAllBytes($candidate)
            $ctx.Response.ContentLength64 = $data.LongLength
            $ctx.Response.OutputStream.Write($data, 0, $data.Length)
            $ctx.Response.Close()
        } catch {
            try { $ctx.Response.StatusCode = 500; $ctx.Response.Close() } catch {}
        }
    }
} finally {
    $listener.Stop()
    $listener.Close()
}
