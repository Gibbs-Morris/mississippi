#!/usr/bin/env pwsh

#requires -Module Pester

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Describe 'Canonical repository setup' {
    BeforeAll {
        $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
        $powerShellPath = Join-Path $PSHOME $(if ($IsWindows) { 'pwsh.exe' } else { 'pwsh' })
        $scriptPath = Join-Path $repoRoot 'setup.ps1'
        function Get-SetupPlan {
            param([string]$Profile, [switch]$InstallPester)
            $json = & $powerShellPath -NoProfile -File $scriptPath -RepositoryRoot $repoRoot -Profile $Profile -InstallPester:$InstallPester -PlanOnly 2>&1 | Out-String
            [pscustomobject]@{ ExitCode = $LASTEXITCODE; Plan = $json | ConvertFrom-Json }
        }
        function Invoke-DocsSetupShim {
            param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$NpmScript)
            $shimRoot = Join-Path $TestDrive $Name
            New-Item -ItemType Directory -Path $shimRoot -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $shimRoot 'node.ps1') -Value "Write-Output 'v22.12.0'"
            $npmVersionProbe = @'
if ($args.Count -eq 1 -and $args[0] -eq '--version') {
    Write-Output '10.9.0'
    exit 0
}
'@
            Set-Content -LiteralPath (Join-Path $shimRoot 'npm.ps1') -Value @($npmVersionProbe, $NpmScript)
            $originalPath = $env:PATH
            $env:PATH = $shimRoot + [IO.Path]::PathSeparator + $originalPath
            try {
                $output = & $powerShellPath -NoProfile -File $scriptPath -RepositoryRoot $repoRoot -Profile Docs -OutputFormat Json 2>&1 | Out-String
                [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
            }
            finally { $env:PATH = $originalPath }
        }
    }

    It 'plans locked core and sample restores without mutating the checkout' {
        $outcome = Get-SetupPlan -Profile Core

        $outcome.ExitCode | Should -Be 0
        @($outcome.Plan.Steps | Where-Object Name -EQ 'restore-core-solution').Arguments | Should -Contain '--locked-mode'
        @($outcome.Plan.Steps | Where-Object Name -EQ 'restore-sample-solution').Arguments | Should -Contain '--locked-mode'
        @($outcome.Plan.Steps | Where-Object Name -EQ 'install-pester').Count | Should -Be 0
    }

    It 'plans docs restore from the lockfile and no lifecycle scripts' {
        $outcome = Get-SetupPlan -Profile Docs

        $outcome.ExitCode | Should -Be 0
        @($outcome.Plan.Steps | Where-Object Name -EQ 'restore-docs').Arguments | Should -Contain 'ci'
        @($outcome.Plan.Steps | Where-Object Name -EQ 'restore-docs').Arguments | Should -Contain '--ignore-scripts'
        @($outcome.Plan.Steps | Where-Object Name -EQ 'install-markdownlint').Arguments | Should -Contain 'ci'
        @($outcome.Plan.Steps | Where-Object Name -EQ 'install-markdownlint').Arguments | Should -Contain '--ignore-scripts'
    }

    It 'keeps browser setup diagnostic-only' {
        $outcome = Get-SetupPlan -Profile Browser

        $outcome.ExitCode | Should -Be 0
        @($outcome.Plan.Steps | Where-Object Name -EQ 'browser-doctor').Arguments | Should -Contain '-Doctor'
        @($outcome.Plan.Steps | Where-Object Executable -EQ 'docker').Count | Should -Be 0
    }

    It 'makes Pester installation explicit' {
        $outcome = Get-SetupPlan -Profile Core -InstallPester

        $outcome.ExitCode | Should -Be 0
        $step = @($outcome.Plan.Steps | Where-Object Name -EQ 'install-pester')
        $step.Count | Should -Be 1
        $step.Arguments -join ' ' | Should -Match 'RequiredVersion 6\.3\.0'
    }

    It 'honors Pester installation for a non-core profile' {
        $outcome = Get-SetupPlan -Profile Docs -InstallPester

        $outcome.ExitCode | Should -Be 0
        @($outcome.Plan.Steps | Where-Object Name -EQ 'install-pester').Count | Should -Be 1
    }

    It 'shares the setup entry point from Copilot workflow source' {
        $workflow = Get-Content -LiteralPath (Join-Path $repoRoot '.github/workflows/copilot-setup-steps.yml') -Raw

        $workflow | Should -Match 'setup\.ps1'
        $workflow | Should -Not -Match 'dotnet tool restore'
    }

    Context 'Validation tool selections' {
        BeforeAll {
            $sources = @{}
            foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repoRoot '.github/workflows') -File -Filter '*.y*ml') {
                $sources[$file.Name] = Get-Content -LiteralPath $file.FullName -Raw
            }
            foreach ($path in @(
                '.config/dotnet-tools.json', 'eng/src/agent-scripts/RepositoryAutomation.psm1',
                'eng/src/agent-scripts/validation-command-catalog.json',
                'eng/tests/orchestrate-powershell-tests.ps1', 'eng/tests/agent-scripts/run-pester-suite.ps1',
                'eng/tests/agent-scripts/run-spring-validation-tests.ps1'
            )) {
                $sources[(Split-Path -Leaf $path)] = Get-Content -LiteralPath (Join-Path $repoRoot $path) -Raw
            }
            $plan = Get-SetupPlan -Profile Core -InstallPester
            $install = $plan.Plan.Steps | Where-Object Name -EQ 'install-pester'
            $pesterVersion = [regex]::Match(($install.Arguments -join ' '), '-RequiredVersion (\d+\.\d+\.\d+)(?=\s|$)').Groups[1].Value

            function Get-ActionInputs {
                param([string]$Step, [int]$Indent)

                $inWith = $false
                foreach ($line in $Step -split '\r?\n') {
                    $value = $line.Trim()
                    if (-not $value -or $value.StartsWith('#')) { continue }
                    $depth = $line.Length - $line.TrimStart().Length
                    if ($depth -le $Indent) {
                        $inWith = $depth -eq $Indent -and $value -cmatch '^with: *(#.*)?$'
                        $childDepth = $null
                        continue
                    }
                    if (-not $inWith) { continue }
                    if ($null -eq $childDepth) { $childDepth = $depth }
                    if ($depth -eq $childDepth) { $value }
                }
            }

            function Assert-ActionInputs {
                param([string]$File, [string]$Action, [string[]]$Inputs, [string]$GitVersion)

                if ($Action -eq 'actions/setup-dotnet') {
                    $selectors = @($Inputs -match '^(global-json-file|dotnet-version):')
                    if ($selectors.Count -ne 1 -or $selectors[0] -cne 'global-json-file: global.json') {
                        throw "$File must select the SDK from global.json"
                    }
                }
                if ($Action -eq 'gittools/actions/gitversion/setup') {
                    $selectors = @($Inputs -match '^versionSpec:')
                    $valid = @("versionSpec: '$GitVersion'", ('versionSpec: "{0}"' -f $GitVersion))
                    if ($selectors.Count -ne 1 -or $selectors[0] -cnotin $valid) {
                        throw "$File must select GitVersion $GitVersion"
                    }
                }
            }

            function Get-CheckedActions {
                param([string]$File, [string]$Workflow, [hashtable]$Pins, [string]$GitVersion)

                # Keep the step's indentation so env and other mappings cannot supply action inputs.
                foreach ($step in $Workflow -split '(?m)(?=^ +- +[a-zA-Z][\w-]*:)') {
                    if ($step -notmatch '(?m)^( *(?:- +)?)uses: +([^\s@]+)@(.+)$') { continue }
                    $action = $Matches[2]
                    if (-not $Pins.ContainsKey($action)) { continue }
                    if ($Matches[3].Trim() -cne $Pins[$action]) { throw "$File has an unexpected $action pin" }
                    $inputs = @(Get-ActionInputs $step $Matches[1].Length)
                    Assert-ActionInputs $File $action $inputs $GitVersion
                    $action
                }
            }

            function Assert-GitVersionCache {
                param([string]$File, [string]$Workflow, [string]$GitVersion)

                $cache = @($Workflow -split '\r?\n' | ForEach-Object { $_.Trim() })
                if (('path: ${{ runner.tool_cache }}/GitVersion.Tool/' + $GitVersion) -cnotin $cache -or
                    ('key: ${{ runner.os }}-${{ runner.arch }}-gitversion-tool-' + $GitVersion) -cnotin $cache) {
                    throw "$File has a stale GitVersion cache"
                }
            }

            function Assert-WorkflowSelections {
                param([hashtable]$Files, [string]$GitVersion)

                # These action releases have no local tool manifest. Check their verified commit and release together.
                $gitTools = '389fe43e6b0189b98c40c43553070ac029304635 # v5.0.0'
                $pins = @{
                    'actions/checkout' = '3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1'
                    'actions/setup-dotnet' = '0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0'
                    'gittools/actions/gitversion/setup' = $gitTools
                    'gittools/actions/gitversion/execute' = $gitTools
                }
                $versioned = @('cleanup', 'full-build', 'mississippi-validation', 'samples-validation',
                    'nuget-prerelease', 'nuget-release', 'sonar-cloud', 'stryker')
                $sdk = $versioned + @('aspire-locked-restore', 'copilot-setup-steps', 'powershell-tests', 'project-reference-hygiene-gate')
                $checkout = $sdk + @('docusaurus', 'markdown-lint', 'pr-metrics', 'src-csproj-description-check')
                foreach ($name in $checkout) {
                    if (-not $Files.ContainsKey("$name.yml")) { throw "Missing workflow $name" }
                }

                $required = @{
                    'actions/checkout' = $checkout
                    'actions/setup-dotnet' = $sdk
                    'gittools/actions/gitversion/setup' = $versioned
                    'gittools/actions/gitversion/execute' = $versioned
                }
                foreach ($file in $Files.Keys -match '\.ya?ml$') {
                    $name = [IO.Path]::GetFileNameWithoutExtension($file)
                    $seen = @(Get-CheckedActions $file $Files[$file] $pins $GitVersion)
                    foreach ($action in $required.Keys) {
                        if ($name -in $required[$action] -and $action -notin $seen) { throw "$file is missing $action" }
                    }
                    if ($name -in 'mississippi-validation', 'samples-validation') {
                        Assert-GitVersionCache $file $Files[$file] $GitVersion
                    }
                }
            }

            function Assert-PesterSelections {
                param([hashtable]$Files, [string]$SetupVersion)

                $catalog = $Files['validation-command-catalog.json'] | ConvertFrom-Json
                $gate = @($catalog.checks | Where-Object id -EQ 'powershell-tests')
                if (-not $SetupVersion -or $gate.Count -ne 1 -or "Pester $SetupVersion" -notin $gate[0].prerequisites) {
                    throw "The validation catalogue must require Pester $SetupVersion"
                }
                $version = [regex]::Escape($SetupVersion)
                $install = @($Files['powershell-tests.yml'] -split '\r?\n' -match '^\s*Install-Module -Name Pester\b')
                if ($install.Count -ne 1 -or $install[0].Split('#')[0] -notmatch "-RequiredVersion $version(\s|$)") {
                    throw "The workflow must install Pester $SetupVersion"
                }
                foreach ($file in 'orchestrate-powershell-tests.ps1', 'run-pester-suite.ps1', 'run-spring-validation-tests.ps1') {
                    if ($Files[$file] -notmatch "(?m)^\s*Import-Module -Name \(Resolve-RepositoryPesterManifest -RequiredVersion $version\)") {
                        throw "$file must select stable Pester $SetupVersion from setup"
                    }
                }
            }

            function Assert-LocalTools {
                param([hashtable]$Tools, [hashtable]$Files)

                $commands = @{
                    'gitversion.tool' = 'dotnet-gitversion'
                    'dotnet-reportgenerator-globaltool' = 'reportgenerator'
                    'dotnet-coverage' = 'dotnet-coverage'
                    'dotnet-sonarscanner' = 'dotnet-sonarscanner'
                    'dotnet-stryker' = 'dotnet-stryker'
                    'jetbrains.dotcover.commandlinetools' = 'dotCover'
                }
                foreach ($package in $commands.Keys) {
                    $tool = $Tools[$package]
                    if ($null -eq $tool -or $tool.version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$' -or
                        $tool.rollForward -ne $false -or $commands[$package] -cnotin $tool.commands) {
                        throw "Missing or unpinned local tool $package"
                    }
                }
                foreach ($file in $Files.Keys -match '\.ya?ml$') {
                    $installs = @($Files[$file] -split '\r?\n' -match '^\s*(?:run:\s+)?dotnet tool (install|update)\s')
                    foreach ($package in $commands.Keys) {
                        if ($installs -match "\s$([regex]::Escape($package))(\s|$)") { throw "$file overrides $package from the manifest" }
                    }
                }
            }

            function Assert-ReportingCommands {
                param([hashtable]$Files)

                $sonar = $Files['sonar-cloud.yml']
                foreach ($command in 'tool restore', 'dotnet-sonarscanner begin', 'dotnet-coverage collect', 'dotnet-sonarscanner end') {
                    if ($sonar -cnotmatch "(?m)^[ \t]*dotnet $command(\s|$)") { throw "Missing Sonar command dotnet $command" }
                }
                if ($Files['RepositoryAutomation.psm1'] -cnotmatch "(?m)^\s*Invoke-RepositoryProcess -FilePath 'dotnet' -Arguments @\('tool','run','reportgenerator',") {
                    throw 'Missing local ReportGenerator command'
                }
                if ($Files['stryker.yml'] -notmatch '(?m)^\s*(run: )?dotnet tool restore\s*$' -or
                    $Files['stryker.yml'] -notmatch '(?m)^\s*pwsh \./eng/src/agent-scripts/mutation-test-mississippi-solution\.ps1 -ReportOnly\s*$') {
                    throw 'Missing Stryker restore or reporting command'
                }
            }

            function Assert-ValidationTools {
                param([hashtable]$Files, [string]$SetupVersion)

                $tools = ($Files['dotnet-tools.json'] | ConvertFrom-Json -AsHashtable).tools
                Assert-LocalTools $tools $Files
                Assert-WorkflowSelections $Files $tools['gitversion.tool'].version
                Assert-PesterSelections $Files $SetupVersion
                Assert-ReportingCommands $Files
            }
        }

        It 'uses the reviewed actions, setup requirements and local tool manifest' {
            Assert-ValidationTools $sources $pesterVersion
        }

        It 'checks valid workflows and displaced <Tool> inputs using <Ending>' -ForEach @(
            @{ Tool = 'SDK'; InputName = 'global-json-file'; Ending = 'LF' }
            @{ Tool = 'GitVersion'; InputName = 'versionSpec'; Ending = 'LF' }
            @{ Tool = 'SDK'; InputName = 'global-json-file'; Ending = 'CRLF' }
            @{ Tool = 'GitVersion'; InputName = 'versionSpec'; Ending = 'CRLF' }
        ) {
            $changed = $sources.Clone()
            $newline = if ($Ending -eq 'LF') { [string][char]10 } else { [string][char]13 + [char]10 }
            foreach ($file in $sources.Keys -match '\.ya?ml$') { $changed[$file] = $sources[$file] -replace '\r?\n', $newline }
            Assert-ValidationTools $changed $pesterVersion
            $changed['cleanup.yml'] = $changed['cleanup.yml'] -replace "with:(?=\r?\n +$InputName\:)", 'env:'
            { Assert-ValidationTools $changed $pesterVersion } | Should -Throw "*$Tool*"
        }

        It 'detects <Tool> drift in <File>' -ForEach @(
            @{ File = 'docusaurus.yml'; Find = 'checkout@[0-9a-f]'; Replace = 'checkout@x'; Tool = 'checkout' }
            @{ File = 'full-build.yml'; Find = 'global-json-file:'; Replace = '# global-json-file:'; Tool = 'SDK' }
            @{ File = 'cleanup.yml'; Find = 'versionSpec: .*'; Replace = 'versionSpec: "0.0.1"'; Tool = 'GitVersion' }
            @{ File = 'samples-validation.yml'; Find = 'gitversion-tool-'; Replace = 'gitversion-tool-old-'; Tool = 'GitVersion cache' }
            @{ File = 'powershell-tests.yml'; Find = '-RequiredVersion'; Replace = '-MinimumVersion'; Tool = 'Pester' }
            @{ File = 'validation-command-catalog.json'; Find = '"Pester [\d.]+"'; Replace = '"Pester 5"'; Tool = 'Pester' }
            @{ File = 'run-pester-suite.ps1'; Find = '-RequiredVersion \S+'; Replace = '-RequiredVersion 5.7.1'; Tool = 'Pester' }
            @{ File = 'dotnet-tools.json'; Find = '"reportgenerator"'; Replace = '"other"'; Tool = 'reportgenerator' }
            @{ File = 'sonar-cloud.yml'; Find = 'dotnet dotnet-coverage'; Replace = '# dotnet dotnet-coverage'; Tool = 'dotnet-coverage' }
            @{ File = 'sonar-cloud.yml'; Find = 'dotnet tool restore'; Replace = 'dotnet tool install -g dotnet-sonarscanner'; Tool = 'overrides dotnet-sonarscanner' }
            @{ File = 'stryker.yml'; Find = '-ReportOnly'; Replace = ''; Tool = 'Stryker' }
        ) {
            $changed = $sources.Clone()
            $changed[$File] = $sources[$File] -replace $Find, $Replace
            { Assert-ValidationTools $changed $pesterVersion } | Should -Throw "*$Tool*"
        }
    }

    It 'executes the Docs profile with controlled node and npm shims' {
        $npmScript = @'
if ($args.Count -ne 2 -or $args[0] -ne 'ci' -or $args[1] -ne '--ignore-scripts') {
    exit 91
}
exit 0
'@
        $outcome = Invoke-DocsSetupShim -Name 'setup-shims' -NpmScript $npmScript

        $outcome.ExitCode | Should -Be 0
        ($outcome.Output | ConvertFrom-Json).Status | Should -Be 'READY'
        Test-Path -LiteralPath (Join-Path $repoRoot '.tools/activate-markdownlint.ps1') -PathType Leaf | Should -BeTrue
    }

    It 'fails without READY when a setup child exits nonzero' {
        $outcome = Invoke-DocsSetupShim -Name 'setup-failure-shims' -NpmScript 'exit 7'

        $outcome.ExitCode | Should -Not -Be 0
        $outcome.Output | Should -Match "Setup step 'restore-docs' failed with exit code 7"
        $outcome.Output | Should -Not -Match '"Status"\s*:\s*"READY"'
    }
}
