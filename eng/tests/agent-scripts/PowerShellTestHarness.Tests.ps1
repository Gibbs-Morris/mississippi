#!/usr/bin/env pwsh

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

BeforeAll {
    $powerShellPath = Join-Path $PSHOME $(if ($IsWindows) { 'pwsh.exe' } else { 'pwsh' })
    $portableHostScript = Join-Path $TestDrive 'portable-host.ps1'
    Set-Content $portableHostScript @'
$env:PATH = ''
$childArguments = @($args | Select-Object -Skip 1)
& $args[0] @childArguments
exit $LASTEXITCODE
'@
}

Describe 'PowerShell test orchestration' {
    BeforeAll {
        $sourceRoot = Split-Path -Parent $PSScriptRoot
        $fixtureRoot = Join-Path $TestDrive 'repository'
        $fixtureTests = Join-Path $fixtureRoot 'eng/tests'
        $fixtureRunners = Join-Path $fixtureTests 'agent-scripts'
        $fixtureModules = Join-Path $fixtureRoot 'eng/src/agent-scripts'
        New-Item -ItemType Directory -Path $fixtureRunners, $fixtureModules, (Join-Path $fixtureRoot '.git') -Force | Out-Null
        Copy-Item (Join-Path $sourceRoot 'orchestrate-powershell-tests.ps1') $fixtureTests
        Copy-Item (Join-Path $sourceRoot '../src/agent-scripts/RepositoryAutomation.psm1') $fixtureModules
        Copy-Item (Join-Path $sourceRoot '../src/agent-scripts/ValidationEvidence.psm1') $fixtureModules
        Copy-Item (Join-Path $sourceRoot '../src/agent-scripts/RepositoryPester.ps1') $fixtureModules
        $orchestrator = Join-Path $fixtureTests 'orchestrate-powershell-tests.ps1'
        $pesterRunners = @(
            'run-repository-automation-tests.ps1',
            'run-spring-validation-tests.ps1',
            'run-scratchpad-task-tests.ps1',
            'run-summarize-coverage-gaps-tests.ps1',
            'run-task-automation-tests.ps1',
            'run-validation-plan-tests.ps1',
            'run-issue-spec-tests.ps1',
            'run-agent-doctor-tests.ps1',
            'run-agent-context-tests.ps1'
        )
        $targetRunner = Join-Path $fixtureRunners $pesterRunners[0]
    }

    AfterAll {
        $fixtureModule = Join-Path $fixtureModules 'RepositoryAutomation.psm1'
        Get-Module RepositoryAutomation -All |
            Where-Object Path -EQ $fixtureModule |
            Remove-Module -Force
    }

    BeforeEach {
        foreach ($stub in $pesterRunners) {
            Set-Content (Join-Path $fixtureRunners $stub) 'param([switch]$PassThru); [pscustomobject]@{ Result = "Passed"; TotalCount = 1; FailedCount = 0 }'
        }
    }

    It 'runs every required suite successfully' {
        $results = & $orchestrator -PassThru 6>$null
        $results.Count | Should -Be 9
        @($results | Where-Object Status -NE 'Passed').Count | Should -Be 0
    }

    It 'stops before launching suites with only Pester <Version> <Label>' -ForEach @(
        @{ Version = '6.4.0'; Label = '' }
        @{ Version = '6.3.0'; Label = 'beta1' }
    ) {
        $modules = Join-Path $TestDrive 'modules'
        $pesterRoot = Join-Path $modules "Pester/$Version"
        New-Item -ItemType Directory -Path $pesterRoot -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $pesterRoot 'Pester.psd1') -Value "@{ ModuleVersion = '$Version'; PrivateData = @{ PSData = @{ Prerelease = '$Label' } } }"
        $output = & $powerShellPath -NoProfile -Command {
            param($ModuleDirectory, $Runner)
            $env:CI = 'true'
            $env:PSModulePath = $ModuleDirectory + [IO.Path]::PathSeparator + (Join-Path $PSHOME 'Modules')
            & $Runner 6>&1
            exit $LASTEXITCODE
        } -Args $modules, $orchestrator 2>&1 | Out-String

        $LASTEXITCODE | Should -Be 1
        $output | Should -Match 'Pester 6\.3\.0 is required'
        $output | Should -Not -Match 'Executing:'
    }

    It 'selects the stable manifest with beta first for <Runner> (preloaded <Preload>)' -ForEach @(
        @{ Runner = 'orchestrate-powershell-tests.ps1'; Preload = $false }
        @{ Runner = 'orchestrate-powershell-tests.ps1'; Preload = $true }
        @{ Runner = 'run-spring-validation-tests.ps1'; Preload = $true }
        @{ Runner = 'run-pester-suite.ps1'; Preload = $true }
    ) {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        foreach ($label in 'beta1', '') {
            $folder = if ($label) { 'a-beta' } else { 'b-release' }
            $module = Join-Path $root "$folder/Pester/6.3.0"
            New-Item -ItemType Directory -Path $module -Force | Out-Null
            Set-Content (Join-Path $module 'Pester.psd1') "@{ RootModule = 'Pester.psm1'; ModuleVersion = '6.3.0'; PrivateData = @{ PSData = @{ Prerelease = '$label' } } }"
            Set-Content (Join-Path $module 'Pester.psm1') @'
function Invoke-Pester {
    Set-Content -LiteralPath (Join-Path $PSScriptRoot 'selected') -Value 'called'
    [pscustomobject]@{ Result = 'Passed'; TotalCount = 1; PassedCount = 1; FailedCount = 0 }
}
'@
        }
        Set-Content $targetRunner 'param([switch]$PassThru); Invoke-Pester'
        $entry = if ($Runner -eq 'orchestrate-powershell-tests.ps1') { $orchestrator } else { Join-Path $PSScriptRoot $Runner }
        & $powerShellPath -NoProfile -Command {
            param($Root, $Entry, $Preload)
            $ErrorActionPreference = 'Stop'
            $env:PSModulePath = @("$Root/a-beta", "$Root/b-release", "$PSHOME/Modules") -join [IO.Path]::PathSeparator
            if ($Preload) {
                $beta = Import-Module Pester -PassThru
                if ($beta.PrivateData.PSData.Prerelease -ne 'beta1') { throw 'The beta was not loaded' }
            }
            $arguments = if ($Entry.EndsWith('run-pester-suite.ps1')) { @{ TestPath = $Entry } } else { @{} }
            & $Entry @arguments 6>$null
            exit $LASTEXITCODE
        } -Args $root, $entry, $Preload
        $LASTEXITCODE | Should -Be 0
        Test-Path -LiteralPath "$root/b-release/Pester/6.3.0/selected" | Should -BeTrue
        Test-Path -LiteralPath "$root/a-beta/Pester/6.3.0/selected" | Should -BeFalse
    }

    It 'preserves outer mocks when the orchestrator invokes the Spring runner' {
        Copy-Item (Join-Path $PSScriptRoot 'run-spring-validation-tests.ps1') $fixtureRunners -Force
        Mock Invoke-Pester { [pscustomobject]@{ Result = 'Passed'; TotalCount = 1; PassedCount = 1; FailedCount = 0 } }
        Mock Get-Date { [datetime]'2001-01-01' }

        $results = @(& $orchestrator -PassThru 6>$null)

        ($results | Where-Object Name -EQ 'run-spring-validation-tests.ps1').Status | Should -Be 'Passed'
        (Get-Date).Year | Should -Be 2001
        Should -Invoke Invoke-Pester -Times 1 -Exactly -ParameterFilter { $Path -like '*SpringValidation.Tests.ps1' -and $PassThru }
    }

    It 'fails a missing runner' {
        Remove-Item -LiteralPath $targetRunner
        $results = & $orchestrator -PassThru 6>$null
        $results[0].Status | Should -Be 'Failed'
        $results[0].Error | Should -BeLike 'Test runner not found:*'
    }

    It 'fails invalid or unsuccessful Pester results: <Case>' -ForEach @(
        @{ Case = 'null'; Body = '' },
        @{ Case = 'no tests'; Body = '[pscustomobject]@{ Result = "Passed"; TotalCount = 0; FailedCount = 0 }' },
        @{ Case = 'container failure'; Body = '[pscustomobject]@{ Result = "Failed"; TotalCount = 1; FailedCount = 0 }' },
        @{ Case = 'test failure'; Body = '[pscustomobject]@{ Result = "Failed"; TotalCount = 1; FailedCount = 1 }' }
    ) {
        Set-Content $targetRunner "param([switch]`$PassThru); $Body"
        $results = & $orchestrator -PassThru 6>$null
        $results[0].Status | Should -Be 'Failed'
        $results[0].Failed | Should -BeGreaterThan 0
    }

    It 'returns process exit code <ExitCode> for Pester outcome <Outcome>' -ForEach @(
        @{ ExitCode = 0; Outcome = 'Passed' },
        @{ ExitCode = 1; Outcome = 'Failed' }
    ) {
        Set-Content $targetRunner "param([switch]`$PassThru); [pscustomobject]@{ Result = '$Outcome'; TotalCount = 1; FailedCount = $ExitCode }"
        & $powerShellPath -NoProfile -File $orchestrator | Out-Null
        $LASTEXITCODE | Should -Be $ExitCode
    }
}

Describe 'Standalone Pester runners' {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $fixture = Join-Path $root 'eng/tests/agent-scripts'
        $scripts = Join-Path $root 'eng/src/agent-scripts'
        New-Item -ItemType Directory -Path $fixture, $scripts -Force | Out-Null
        Copy-Item (Join-Path $PSScriptRoot '../../src/agent-scripts/RepositoryPester.ps1') $scripts
        Copy-Item (Join-Path $PSScriptRoot 'run-pester-suite.ps1') $fixture
    }

    It 'returns <ExitCode> for <Case> through <Runner>' -ForEach @(
        foreach ($scenario in @(
            @{ Case = 'passing'; Body = "Describe 'Suite' { It 'passes' { 1 | Should -Be 1 } }"; ExitCode = 0 },
            @{ Case = 'discovery failure'; Body = "throw 'discovery failure'"; ExitCode = 1 },
            @{ Case = 'empty discovery'; Body = ''; ExitCode = 1 },
            @{ Case = 'failed test'; Body = "Describe 'Suite' { It 'fails' { 1 | Should -Be 2 } }"; ExitCode = 1 }
        )) {
            @{ Runner = 'run-pester-suite.ps1'; TestFile = 'Suite.Tests.ps1'; Case = $scenario.Case; Body = $scenario.Body; ExitCode = $scenario.ExitCode }
        }
        foreach ($suite in @(
            @{ Runner = 'run-scratchpad-task-tests.ps1'; TestFile = 'scratchpad-task-scripts.Tests.ps1' },
            @{ Runner = 'run-summarize-coverage-gaps-tests.ps1'; TestFile = 'summarize-coverage-gaps.Tests.ps1' },
            @{ Runner = 'run-task-automation-tests.ps1'; TestFile = 'TaskAutomation.Tests.ps1' },
            @{ Runner = 'run-validation-plan-tests.ps1'; TestFile = 'ValidationPlan.Tests.ps1' },
            @{ Runner = 'run-issue-spec-tests.ps1'; TestFile = 'IssueSpec.Tests.ps1' },
            @{ Runner = 'run-agent-doctor-tests.ps1'; TestFile = 'AgentDoctor.Tests.ps1' },
            @{ Runner = 'run-agent-context-tests.ps1'; TestFile = 'AgentContext.Tests.ps1' }
        )) {
            @{ Runner = $suite.Runner; TestFile = $suite.TestFile; Case = 'wrapper failure propagation'; Body = "Describe 'Suite' { It 'fails' { 1 | Should -Be 2 } }"; ExitCode = 1 }
        }
    ) {
        if ($Runner -ne 'run-pester-suite.ps1') { Copy-Item (Join-Path $PSScriptRoot $Runner) $fixture }
        Set-Content (Join-Path $fixture $TestFile) $Body
        $runnerArguments = if ($Runner -eq 'run-pester-suite.ps1') { @('-TestPath', (Join-Path $fixture $TestFile)) } else { @() }
        & $powerShellPath -NoProfile -File (Join-Path $fixture $Runner) @runnerArguments | Out-Null
        $LASTEXITCODE | Should -Be $ExitCode
    }

    It 'aggregates a late repository automation test with exit <ExitCode>' -ForEach @(
        @{ ExpectedValue = 1; ExitCode = 0 },
        @{ ExpectedValue = 2; ExitCode = 1 }
    ) {
        Copy-Item (Join-Path $PSScriptRoot 'run-repository-automation-tests.ps1') $fixture

        foreach ($file in (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.Tests.ps1' -File)) {
            $expectation = if ($file.Name -eq 'PrFeedbackSkill.Tests.ps1') { $ExpectedValue } else { 1 }
            Set-Content -LiteralPath (Join-Path $fixture $file.Name) -Value "Describe '$($file.BaseName)' { It 'runs' { 1 | Should -Be $expectation } }"
        }

        & $powerShellPath -NoProfile -File (Join-Path $fixture 'run-repository-automation-tests.ps1') | Out-Null
        $LASTEXITCODE | Should -Be $ExitCode
    }
}

Describe 'Build entry point process boundaries' {
    It 'forwards pipeline options and handles child exit <ExitCode>' -ForEach @(
        @{ ExitCode = 0 },
        @{ ExitCode = 7 }
    ) {
        $fixture = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $scripts = Join-Path $fixture 'eng/src/agent-scripts'
        New-Item -ItemType Directory -Path $scripts -Force | Out-Null
        Copy-Item (Join-Path $PSScriptRoot '../../../go.ps1') $fixture
        Set-Content (Join-Path $scripts 'orchestrate-solutions.ps1') "param([string]`$Configuration, [switch]`$SkipCleanup, [switch]`$IncludeMutation, [string]`$LeaseDirectory); Write-Output ([string]::Join('|', `$Configuration, `$SkipCleanup, `$IncludeMutation, `$LeaseDirectory)); exit $ExitCode"
        $output = & $powerShellPath -NoProfile -File $portableHostScript (Join-Path $fixture 'go.ps1') -Configuration Debug -SkipCleanup -IncludeMutation -LeaseDirectory shared-leases 2>&1 | Out-String
        $LASTEXITCODE | Should -Be $(if ($ExitCode -eq 0) { 0 } else { 1 })
        $output | Should -Match 'Debug\|True\|True\|shared-leases'
        $output.Contains('SUCCESS: Main pipeline orchestration completed successfully') | Should -Be ($ExitCode -eq 0)
    }

    It 'handles the final-build child exit code in quick-build: <ExitCode>' -ForEach @(
        @{ ExitCode = 0; WrapperExit = 0 },
        @{ ExitCode = 7; WrapperExit = 1 }
    ) {
        $fixture = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $scripts = Join-Path $fixture 'eng/src/agent-scripts'
        New-Item -ItemType Directory -Path $scripts -Force | Out-Null
        Copy-Item (Join-Path $PSScriptRoot '../../../quick-build.ps1') $fixture
        Set-Content (Join-Path $scripts 'final-build-solutions.ps1') "param([string]`$Configuration, [string]`$LeaseDirectory); Write-Output ('FINAL:' + `$Configuration + '|' + `$LeaseDirectory); exit $ExitCode"
        $output = & $powerShellPath -NoProfile -File $portableHostScript (Join-Path $fixture 'quick-build.ps1') -Configuration Debug -LeaseDirectory shared-leases 2>&1 | Out-String
        $LASTEXITCODE | Should -Be $WrapperExit
        $output | Should -Match 'FINAL:Debug\|shared-leases'
        $output.Contains('QUICK BUILD COMPLETED SUCCESSFULLY') | Should -Be ($ExitCode -eq 0)
        if ($ExitCode -ne 0) { $output | Should -Match 'failed[\s|]+with[\s|]+exit[\s|]+code:?[\s|]+7' }
    }

    It 'runs both steps after success and stops after a failed child: <EntryPoint> <ExitCode>' -ForEach @(
        @{ ExitCode = 0; EntryPoint = 'build.ps1'; Prefix = 'build'; Summary = 'ALL REQUESTED BUILDS COMPLETED SUCCESSFULLY' },
        @{ ExitCode = 7; EntryPoint = 'build.ps1'; Prefix = 'build'; Summary = 'ALL REQUESTED BUILDS COMPLETED SUCCESSFULLY' },
        @{ ExitCode = 0; EntryPoint = 'clean-up.ps1'; Prefix = 'clean-up'; Summary = 'ALL CLEANUP OPERATIONS COMPLETED SUCCESSFULLY' },
        @{ ExitCode = 7; EntryPoint = 'clean-up.ps1'; Prefix = 'clean-up'; Summary = 'ALL CLEANUP OPERATIONS COMPLETED SUCCESSFULLY' }
    ) {
        $fixture = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $scripts = Join-Path $fixture 'eng/src/agent-scripts'
        New-Item -ItemType Directory -Path $scripts -Force | Out-Null
        Copy-Item (Join-Path $PSScriptRoot '../../../' $EntryPoint) $fixture
        if ($Prefix -in @('build', 'clean-up')) {
            $failureStatement = if ($ExitCode -eq 0) { '' } else { "throw 'CORE failed with exit code: $ExitCode'" }
            @"
function Get-RepositoryRoot { return (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent `$PSScriptRoot))) }
function Enter-RepositoryExecutionLease { param([string]`$RepoRoot, [string]`$OperationId, [string]`$LeaseDirectory); [pscustomobject]@{ RepositoryRoot = `$RepoRoot; OwnsStream = `$false } }
function Exit-RepositoryExecutionLease { param([object]`$Lease) }
function Invoke-MississippiSolutionBuild { param([string]`$Configuration, [string]`$RepoRoot); Write-Output ('CORE:' + `$Configuration); $failureStatement }
function Invoke-SampleSolutionBuild { param([string]`$Configuration, [string]`$RepoRoot); Write-Output ('SAMPLES:' + `$Configuration) }
function Invoke-MississippiSolutionCleanup { param([string]`$RepoRoot); Write-Output 'CORE:'; $failureStatement }
function Invoke-SampleSolutionCleanup { param([string]`$RepoRoot); Write-Output 'SAMPLES:' }
Export-ModuleMember -Function Get-RepositoryRoot, Enter-RepositoryExecutionLease, Exit-RepositoryExecutionLease, Invoke-MississippiSolutionBuild, Invoke-SampleSolutionBuild, Invoke-MississippiSolutionCleanup, Invoke-SampleSolutionCleanup
"@ | Set-Content (Join-Path $scripts 'RepositoryAutomation.psm1')
        }
        else {
            Set-Content (Join-Path $scripts "$Prefix-mississippi-solution.ps1") "param([string]`$Configuration); Write-Output ('CORE:' + `$Configuration); exit $ExitCode"
            Set-Content (Join-Path $scripts "$Prefix-sample-solution.ps1") "param([string]`$Configuration); Write-Output ('SAMPLES:' + `$Configuration); exit 0"
        }
        $options = if ($Prefix -eq 'build') { @('-Configuration', 'Debug') } else { @() }
        $expectedConfiguration = if ($Prefix -eq 'build') { 'Debug' } else { '' }
        $output = & $powerShellPath -NoProfile -File $portableHostScript (Join-Path $fixture $EntryPoint) @options 2>&1 | Out-String
        if ($ExitCode -eq 0) {
            $LASTEXITCODE | Should -Be 0
            $output | Should -Match "SAMPLES:$expectedConfiguration"
            $output | Should -Match $Summary
        }
        else {
            $LASTEXITCODE | Should -Be 1
            $output | Should -Not -Match 'SAMPLES:'
            $output | Should -Match 'CORE failed[\s|]+with[\s|]+exit[\s|]+code:?[\s|]+7'
        }
        $output | Should -Match "CORE:$expectedConfiguration"
    }
}
