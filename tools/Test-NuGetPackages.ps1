#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Version,

    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repoRoot = Split-Path -Parent $PSScriptRoot
$packageDirectory = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory, (Get-Location).ProviderPath))
$consumerDirectory = Join-Path $packageDirectory ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $consumerDirectory | Out-Null

try {
    $packageSource = Join-Path $consumerDirectory 'feed'
    dotnet pack (Join-Path $repoRoot 'src/ApexPack.Core/ApexPack.Core.csproj') --configuration Release --output $packageSource "-p:Version=$Version"
    dotnet pack (Join-Path $repoRoot 'src/ApexPack.Generator/ApexPack.Generator.csproj') --configuration Release --output $packageSource "-p:Version=$Version"

    '<Project />' | Set-Content -LiteralPath (Join-Path $consumerDirectory 'Directory.Build.props')

    $consumerProject = Join-Path $consumerDirectory 'PackageSmoke.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFrameworks>net9.0;net10.0;net11.0</TargetFrameworks>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ApexPack.Core" Version="[$Version]" />
    <PackageReference Include="ApexPack.Generator" Version="[$Version]" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $consumerProject

    @'
using System;
using ApexPack;

_ = typeof(Reading.__ApexRootFormatter);
var source = new Reading { Value = 42 };
var restored = ApexPackSerializer.Deserialize<Reading>(ApexPackSerializer.Serialize(source));
if (restored?.Value != source.Value)
{
    throw new InvalidOperationException("The package round trip returned the wrong value.");
}
Console.WriteLine($"Package round trip passed on .NET {Environment.Version}.");

[ApexPackable]
public partial class Reading
{
    public int Value { get; set; }
}
'@ | Set-Content -LiteralPath (Join-Path $consumerDirectory 'Program.cs')

    $consumerPackages = Join-Path $consumerDirectory 'restored-packages'
    dotnet restore $consumerProject --source $packageSource --packages $consumerPackages --no-http-cache
    dotnet build $consumerProject --configuration Release --no-restore

    foreach ($framework in 'net9.0', 'net10.0', 'net11.0') {
        dotnet run --project $consumerProject --configuration Release --framework $framework --no-build
    }

    $verifiedPackages = Get-ChildItem -LiteralPath $packageSource -Filter '*.nupkg' -File
    Copy-Item -LiteralPath $verifiedPackages.FullName -Destination $packageDirectory
}
finally {
    # The nested directory was created by this invocation.
    $resolvedConsumer = (Resolve-Path -LiteralPath $consumerDirectory).ProviderPath
    if ((Split-Path -Parent $resolvedConsumer) -eq $packageDirectory) {
        Remove-Item -LiteralPath $resolvedConsumer -Recurse -Force
    }
}
