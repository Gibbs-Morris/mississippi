#!/usr/bin/env pwsh
[CmdletBinding()]
param([string]$OutputRoot = [IO.Path]::GetTempPath())

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '../../src/agent-scripts/RepositoryAutomation.psm1')

function Invoke-ClientDotnet {
    param([string]$Directory, [string]$Log, [string[]]$Arguments, [switch]$ExpectMissingFeature)

    $result = Invoke-RepositoryProcess -FilePath dotnet -Arguments $Arguments -WorkingDirectory $Directory -PassThru
    $output = @($result.StdOut, $result.StdErr) -join [Environment]::NewLine
    Set-Content -LiteralPath $Log -Value $output
    if ($ExpectMissingFeature) {
        if ($result.ExitCode -ne 1 -or $result.CaptureIncomplete -or $output -notmatch 'error CS0246:.*\bFeatures\b') {
            throw "Expected CS0246 for the missing Features namespace. See $Log"
        }
    }
    elseif (-not $result.Success) { throw "dotnet failed. See $Log" }
}

function New-ClientFeed {
    param([string]$Repository, [string]$Run, [string]$Version)

    $sdk = Join-Path $Repository 'src/Sdk.Client/Sdk.Client.csproj'
    $build = Join-Path $Run 'build'
    $options = @("-p:ArtifactsPath=$build", '-m:2', '-warnaserror')
    Invoke-ClientDotnet $Repository "$Run/restore.log" (@('restore', $sdk, '--locked-mode', '-p:Configuration=Release') + $options)
    Invoke-ClientDotnet $Repository "$Run/build.log" (@('build', $sdk, '-c', 'Release', '--no-restore', "-p:Version=$Version") + $options)

    # Pack only the SDK and its restored project dependencies, just as a release packs the built solution.
    $assets = Get-Content -LiteralPath "$build/obj/Sdk.Client/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $projects = @($sdk) + @($assets.libraries.Values | Where-Object type -eq 'project' | ForEach-Object {
        [IO.Path]::GetFullPath($_.msbuildProject, (Split-Path -Parent $sdk))
    })
    $solution = [xml]'<Solution />'
    foreach ($path in $projects) {
        $node = $solution.CreateElement('Project')
        $node.SetAttribute('Path', [IO.Path]::GetRelativePath($Run, $path).Replace('\', '/'))
        $null = $solution.DocumentElement.AppendChild($node)
    }
    $solution.Save("$Run/client.slnx")
    $pack = @('pack', "$Run/client.slnx", '-c', 'Release', '--no-build', '-o', "$Run/feed", "-p:PackageVersion=$Version")
    Invoke-ClientDotnet $Repository "$Run/pack.log" ($pack + $options)
}

function Test-ClientRestore {
    param([string]$Directory, [string]$Run, [string]$Version, [string[]]$References)

    $assets = Get-Content -LiteralPath "$Directory/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    if ($assets.packageFolders.Count -ne 1 -or -not $assets.packageFolders.ContainsKey((Join-Path $Run 'cache')) -or
        $assets.project.restore.frameworks['net11.0'].projectReferences.Count) {
        throw "Unexpected project reference or package cache in $Directory"
    }
    $direct = $assets.project.frameworks['net11.0'].dependencies.Keys
    if (Compare-Object $References @($direct)) { throw "Unexpected direct package references in $Directory" }
    $packages = @($assets.libraries.Keys -like 'Mississippi.*')
    if ("Mississippi.Sdk.Client/$Version" -notin $packages) { throw 'Missing local SDK.' }
    foreach ($key in $packages) {
        $id, $resolved = $key.Split('/')
        $path = Join-Path "$Run/cache" $assets.libraries[$key].path
        $metadata = Get-Content -LiteralPath "$path/.nupkg.metadata" -Raw | ConvertFrom-Json
        if ($resolved -ne $Version -or $metadata.source -ne (Join-Path $Run 'feed')) {
            throw "Unexpected package $key from $($metadata.source)"
        }
        $local = Get-FileHash -LiteralPath "$Run/feed/$id.$Version.nupkg"
        $cached = Get-FileHash -LiteralPath (Join-Path $path "$id.$Version.nupkg".ToLowerInvariant())
        if ($local.Hash -ne $cached.Hash) { throw "Cached package differs from the local archive for $key" }
        if ($id -match '\.Generators$|\.Generators\.Core$') { throw "Compiler package in the application graph: $id" }
    }
    $packages | Set-Content -LiteralPath "$Directory/packages.txt"
    return $assets
}

function Test-ClientRuntime {
    param([string]$Bin, [string]$Run, [string]$Version, [hashtable]$Assets)

    $compilerFiles = @(Get-ChildItem -LiteralPath $Bin -File -Recurse | Where-Object Name -Match (
        '^(Mississippi\..*\.Generators(\.Core)?|Microsoft\.CodeAnalysis(\.CSharp)?)\.dll$'))
    if ($compilerFiles.Count -eq 0) { return }

    # Orleans already ships Roslyn Common. Allow only its exact runtime file at the application root.
    $graph = $Assets.targets['net11.0']
    $orleans = $graph["Mississippi.Common.Abstractions/$Version"].dependencies['Microsoft.Orleans.Sdk']
    $common = $graph["Microsoft.Orleans.Sdk/$orleans"].dependencies['Microsoft.CodeAnalysis.Common']
    $package = "Microsoft.CodeAnalysis.Common/$common"
    $files = @($graph[$package].runtime.Keys -like '*/Microsoft.CodeAnalysis.dll')
    if ($compilerFiles.Count -ne 1 -or $files.Count -ne 1 -or
        $compilerFiles[0].FullName -cne (Join-Path $Bin 'Microsoft.CodeAnalysis.dll')) {
        throw "Unexpected compiler assemblies in $Bin"
    }
    $expected = Join-Path $Run 'cache' $Assets.libraries[$package].path $files[0]
    if ((Get-FileHash -LiteralPath $compilerFiles[0].FullName).Hash -ne (Get-FileHash -LiteralPath $expected).Hash) {
        throw "Microsoft.CodeAnalysis.dll in $Bin differs from the Orleans dependency $package."
    }
}

function Test-ClientConsumer {
    param([string]$Run, [string]$Version, [ValidateSet('control', 'sdk', 'overlap')][string]$Case)

    $directory = Join-Path $Run $Case
    $null = New-Item -ItemType Directory -Path $directory
    Copy-Item -LiteralPath "$PSScriptRoot/Domain", "$PSScriptRoot/Program.cs", "$PSScriptRoot/OrderHandler.cs",
        "$PSScriptRoot/../../../tests/Sdk.Client.L0Tests/ClientPackageInspector.cs" -Destination $directory -Recurse
    $project = 'TestApp.Client.csproj'
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <CompilerGeneratedFilesOutputPath>obj/generated</CompilerGeneratedFilesOutputPath>
  </PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath "$directory/$project"

    $references = @('Mississippi.Sdk.Client')
    if ($Case -eq 'overlap') { $references += 'Mississippi.Inlet.Client' }
    foreach ($id in $references) {
        Invoke-ClientDotnet $directory "$directory/$id.log" @('add', $project, 'package', $id, '--version', "[$Version]", '--no-restore')
    }
    Invoke-ClientDotnet $directory "$directory/restore.log" @('restore', $project, '--configfile', "$Run/NuGet.Config",
        '--packages', (Join-Path $Run 'cache'), '-warnaserror')
    $assets = Test-ClientRestore $directory $Run $Version $references
    $control = $Case -eq 'control'
    $build = @('build', $project, '--no-restore', '-c', 'Release', '-warnaserror', '-p:UseSharedCompilation=false')
    if ($control) { $build += '-p:RemoveClientGenerator=true' }
    Invoke-ClientDotnet $directory "$directory/build.log" $build -ExpectMissingFeature:$control
    if ($control) { return }

    foreach ($name in @('TestApp.Client.Features.OrderAggregate.Dtos.CreateOrderRequestDto.g.cs', 'OrderAggregateFeatureRegistration.g.cs')) {
        $files = @(Get-ChildItem -LiteralPath "$directory/obj/generated" -File -Filter $name -Recurse)
        if ($files.Count -ne 1) { throw "Expected one $name, found $($files.Count)." }
    }
    $bin = "$directory/bin/Release/net11.0"
    Test-ClientRuntime $bin $Run $Version $assets
    $sdk = Join-Path $Run 'cache' $assets.libraries["Mississippi.Sdk.Client/$Version"].path
    Invoke-ClientDotnet $directory "$directory/run.log" @("$bin/TestApp.Client.dll", "$Run/feed/Mississippi.Sdk.Client.$Version.nupkg",
        "$directory/analyzers.txt", "$Run/control/analyzers.txt", (Join-Path $sdk 'analyzers/dotnet/cs'))
    Get-Content -LiteralPath "$directory/run.log"
}

$repository = Get-RepositoryRoot -StartPath $PSScriptRoot
$id = [guid]::NewGuid().ToString('N')
$version = "0.0.1-client.g$id"
$run = Join-Path (Resolve-Path -LiteralPath $OutputRoot).Path "sdk-$($id.Substring(0, 10))"
$relative = [IO.Path]::GetRelativePath($repository, $run)
if (-not [IO.Path]::IsPathRooted($relative) -and $relative -notmatch '^\.\.[\\/]') { throw 'Choose a directory outside the checkout.' }
$null = New-Item -ItemType Directory -Path $run
'# Ignore response files above the isolated SDK proof.' | Set-Content -LiteralPath "$run/Directory.Build.rsp"
Write-Host "Client SDK $version. Evidence in $run"
$lease = Enter-RepositoryExecutionLease -RepoRoot $repository -OperationId "client-package-$id"
try {
    New-ClientFeed $repository $run $version
}
finally { Exit-RepositoryExecutionLease -Lease $lease }

Copy-Item -LiteralPath "$repository/global.json" -Destination $run
'<Project />' | Set-Content -LiteralPath "$run/Directory.Build.props"
'<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>' |
    Set-Content -LiteralPath "$run/Directory.Packages.props"
@'
<Project>
  <Target Name="RecordClientAnalyzers" BeforeTargets="CoreCompile">
    <ItemGroup Condition="'$(RemoveClientGenerator)' == 'true'">
      <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'Mississippi.Inlet.Client.Generators'" />
    </ItemGroup>
    <WriteLinesToFile File="analyzers.txt" Lines="@(Analyzer->'%(FullPath)')" Overwrite="true" />
  </Target>
</Project>
'@ | Set-Content -LiteralPath "$run/Directory.Build.targets"
@'
<configuration>
  <packageSources>
    <clear />
    <add key="client" value="feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
  <packageSourceMapping>
    <clear />
    <packageSource key="client"><package pattern="Mississippi.*" /></packageSource>
    <packageSource key="nuget.org">
      <package pattern="Microsoft.*" />
      <package pattern="System.*" />
      <package pattern="Humanizer.Core" />
      <package pattern="Newtonsoft.Json" />
    </packageSource>
  </packageSourceMapping>
</configuration>
'@ | Set-Content -LiteralPath "$run/NuGet.Config"
foreach ($case in @('control', 'sdk', 'overlap')) { Test-ClientConsumer $run $version $case }
Write-Host "PASS: Client package, missing-generator control and second reference. Evidence in $run"
exit 0
