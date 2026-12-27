#!/usr/bin/env pwsh
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

BeforeDiscovery {
    Import-Module (Join-Path $PSScriptRoot '../../src/agent-scripts/RepositoryAutomation.psm1') -Force
}

Describe 'Spring validation runner' {
    BeforeAll {
        $runner = Join-Path $PSScriptRoot 'run-spring-validation-tests.ps1'
    }

    BeforeEach {
        Mock Import-Module {}
    }

    It 'rejects empty discovery in pass-through mode' {
        Mock Invoke-Pester { [pscustomobject]@{ PassedCount = 0; FailedCount = 0 } }
        { & $runner -PassThru } | Should -Throw '*did not execute*'
    }

    It 'returns passing results to the orchestrator' {
        Mock Invoke-Pester { [pscustomobject]@{ PassedCount = 1; FailedCount = 0 } }
        (& $runner -PassThru).PassedCount | Should -Be 1
    }

    It 'preserves failures for the orchestrator to reject' {
        Mock Invoke-Pester { [pscustomobject]@{ PassedCount = 1; FailedCount = 1 } }
        (& $runner -PassThru).FailedCount | Should -Be 1
    }
}

Describe 'Spring test project boundaries' {
    BeforeAll {
        $springRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../samples/Spring'))
    }

    It 'keeps Playwright out of L2 and the shared application harness dependency graphs' {
        foreach ($name in @('Spring.L2Tests', 'Spring.TestHarness')) {
            $lock = Get-Content (Join-Path $springRoot "$name/packages.lock.json") -Raw | ConvertFrom-Json
            foreach ($framework in $lock.dependencies.PSObject.Properties) {
                @($framework.Value.PSObject.Properties.Name) | Should -Not -Contain 'Microsoft.Playwright'
            }
        }
    }

    It 'shares application setup without making either test project reference another test project' {
        foreach ($level in @('L2', 'L3')) {
            [xml]$project = Get-Content (Join-Path $springRoot "Spring.${level}Tests/Spring.${level}Tests.csproj") -Raw
            $references = @($project.SelectNodes('//ProjectReference') | ForEach-Object { $_.Include.Replace('\', '/') })
            $references | Should -Contain '../Spring.TestHarness/Spring.TestHarness.csproj'
            @($references | Where-Object { $_ -match '/Spring\.L[0-4]Tests/' }).Count | Should -Be 0
        }
    }

    It 'explicitly keeps the xUnit fixture harness out of test discovery' {
        [xml]$project = Get-Content (Join-Path $springRoot 'Spring.TestHarness/Spring.TestHarness.csproj') -Raw
        $project.SelectSingleNode('//IsTestProject').InnerText | Should -Be 'false'
    }
}

Describe 'Aspire validation workflow order' {
    It 'prepares pinned tools before the first build in <Workflow>' -ForEach @(
        @{ Workflow = 'mississippi-validation' }
        @{ Workflow = 'samples-validation' }
        @{ Workflow = 'aspire-locked-restore' }
    ) {
        $yaml = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../../../.github/workflows/$Workflow.yml") -Raw
        $setup = [regex]::Match($yaml, '(?m)^\s*(?:\$tools = )?Initialize-RepositoryAspire .*?-ForGitHubActions')
        $build = [regex]::Match($yaml, '(?m)^\s*(Invoke-SolutionBuild|dotnet build)\s')
        $setup.Success | Should -BeTrue
        $build.Success | Should -BeTrue
        $restore = $yaml.IndexOf('--locked-mode')
        $restore | Should -BeGreaterThan 0
        $restore | Should -BeLessThan $build.Index
        $setup.Index | Should -BeLessThan $build.Index
        if ($Workflow -eq 'aspire-locked-restore') {
            $smoke = $yaml -split '(?m)^      - name: ' | Where-Object { $_ -match 'AspireCliPath run --apphost' }
            $yaml | Should -Match 'id: aspire'
            $yaml | Should -Match ([regex]::Escape('dcp_directory=$($tools.DcpDirectory)'))
            $yaml | Should -Match ([regex]::Escape('dashboard_path=$($tools.DashboardPath)'))
            $smoke | Should -Match ([regex]::Escape('ASPIRE_DCP_PATH: ${{ steps.aspire.outputs.dcp_directory }}'))
            $smoke | Should -Match ([regex]::Escape('ASPIRE_DASHBOARD_PATH: ${{ steps.aspire.outputs.dashboard_path }}'))
            $smoke | Should -Match 'AspireCliPath run --apphost .*--no-build'
            $yaml | Should -Match 'AspireCliPath stop --apphost'
        }
        else {
            $cache = $yaml.IndexOf('id: aspire')
            $cache | Should -BeGreaterThan 0
            $cache | Should -BeLessThan $setup.Index
            $setup.Value | Should -Match '-Version \$env:ASPIRE_VERSION'
            foreach ($level in @('L0Tests', 'L1Tests', 'L2Tests')) {
                $yaml.IndexOf("-TestLevels $level") | Should -BeGreaterThan $build.Index
            }
            if ($Workflow -eq 'samples-validation') {
                $yaml.IndexOf('./test-spring.ps1 -TestLevel L3') | Should -BeGreaterThan $build.Index
            }
        }
    }
}

Describe 'Spring validation' {
    InModuleScope RepositoryAutomation {
        BeforeAll {
            $nativeProcess = (Get-Command Invoke-RepositoryProcess).ScriptBlock

            function New-TestAspireExecutable([string]$Path) {
                $null = New-Item -Path $Path -ItemType File -Value 'binary' -Force
                if (-not $IsWindows) {
                    [IO.File]::SetUnixFileMode($Path, [IO.File]::GetUnixFileMode($Path) -bor [IO.UnixFileMode]::UserExecute)
                }
            }
        }

        BeforeEach {
            $repo = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
            $null = New-Item -ItemType Directory -Path $repo
            '<Project><ItemGroup><PackageVersion Include="Aspire.Hosting.AppHost" Version="17.0.2" /></ItemGroup></Project>' |
                Set-Content (Join-Path $repo 'Directory.Packages.props')
            $toolPath = Join-Path $repo 'artifacts/tools/aspire-17.0.2'
            $cli = Join-Path $toolPath $(if ($IsWindows) { 'aspire.cmd' } else { 'aspire' })
            $aspireHome = Join-Path $repo 'artifacts/tools/aspire-home-17.0.2'
            $bundle = Join-Path $aspireHome 'bundle'
            $suffix = if ($IsWindows) { '.exe' } else { '' }
            $dcp = Join-Path $bundle "dcp/dcp$suffix"
            $dashboard = Join-Path $bundle "dashboard/Aspire.Dashboard$suffix"
            $marker = Join-Path $aspireHome '.aspire-bundle-version'
            Mock Invoke-RepositoryProcess {
                $null = New-Item -Path $cli -ItemType File -Force
            } -ParameterFilter { $FilePath -eq 'dotnet' -and $Arguments[0] -eq 'tool' }
            Mock Invoke-RepositoryProcess {
                $env:ASPIRE_HOME | Should -BeExactly $aspireHome
                New-TestAspireExecutable $dcp
                New-TestAspireExecutable $dashboard
                Set-Content -LiteralPath $marker -Value '17.0.2+test|100|123'
            } -ParameterFilter { $FilePath -eq $cli -and $Arguments[0] -eq 'setup' }
            Mock Invoke-RepositoryProcess {
                & $nativeProcess -FilePath $FilePath -Arguments $Arguments -ErrorMessage $ErrorMessage
            } -ParameterFilter { $FilePath -eq 'test' }
            Mock Invoke-RepositoryProcess {
                if ($FilePath -eq 'docker') { return 'linux' }
                if ($Arguments[0] -eq '--version') { return $(if ($FilePath -eq 'dotnet') { '11.0.101' } else { '17.0.2+test' }) }
            }
        }

        It 'prepares the pinned tool once and verifies the CLI and bundle on cold and warm runs' {
            $oldHome = $env:ASPIRE_HOME
            $oldEnv = $env:GITHUB_ENV
            $oldPath = $env:GITHUB_PATH
            try {
                $env:GITHUB_ENV = Join-Path $repo 'github-env'
                $env:GITHUB_PATH = Join-Path $repo 'github-path'
                $cold = Initialize-RepositoryAspire -RepoRoot $repo -ForGitHubActions
                $warm = Initialize-RepositoryAspire -RepoRoot $repo
                @($cold) | Should -HaveCount 1
                @($warm) | Should -HaveCount 1
                $warm.CliPath | Should -BeExactly $cli
                $cold.CliPath | Should -BeExactly $warm.CliPath
                $cold.BundlePath | Should -BeExactly $warm.BundlePath
                $warm.BundlePath | Should -BeExactly $bundle
                foreach ($tools in @($cold, $warm)) {
                    $tools.DcpDirectory | Should -BeExactly (Split-Path -Parent $dcp)
                    $tools.DashboardPath | Should -BeExactly $dashboard
                }
                $env:ASPIRE_HOME | Should -Be $oldHome
                Get-Content -LiteralPath $env:GITHUB_PATH | Should -BeExactly $toolPath
                $settings = Get-Content -LiteralPath $env:GITHUB_ENV
                $settings | Should -Contain "AspireCliPath=$cli"
                $settings | Should -Contain "AspireCliBundlePath=$bundle"
                $settings | Should -Contain "ASPIRE_HOME=$aspireHome"
                $settings | Should -HaveCount 3
                Should -Invoke Invoke-RepositoryProcess -Times 1 -Exactly -ParameterFilter {
                    $FilePath -eq 'dotnet' -and ($Arguments -join ' ') -eq "tool install Aspire.Cli --version 17.0.2 --tool-path $toolPath"
                }
                Should -Invoke Invoke-RepositoryProcess -Times 2 -Exactly -ParameterFilter {
                    $FilePath -eq $cli -and $Arguments[0] -eq '--version'
                }
                Should -Invoke Invoke-RepositoryProcess -Times 2 -Exactly -ParameterFilter {
                    $FilePath -eq $cli -and ($Arguments -join ' ') -eq "setup --install-path $aspireHome --non-interactive"
                }
            }
            finally {
                $env:GITHUB_ENV = $oldEnv
                $env:GITHUB_PATH = $oldPath
            }
        }

        It 'rejects a warm bundle with a nonexecutable <Asset> on Unix' -Skip:$IsWindows -ForEach @(
            @{ Asset = 'DCP' }
            @{ Asset = 'dashboard' }
        ) {
            $null = Initialize-RepositoryAspire -RepoRoot $repo
            $path = if ($Asset -eq 'DCP') { $dcp } else { $dashboard }
            [IO.File]::SetUnixFileMode($path, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite)
            (Get-Item -LiteralPath $path).Length | Should -BeGreaterThan 0
            # Simulate a successful warm setup that leaves the cached file unchanged.
            Mock Invoke-RepositoryProcess {} -ParameterFilter { $Arguments[0] -eq 'setup' }
            { Initialize-RepositoryAspire -RepoRoot $repo } | Should -Throw "*not executable: $path*"
            Should -Invoke Invoke-RepositoryProcess -Times 1 -Exactly -ParameterFilter { $Arguments[0] -eq 'tool' }
        }

        It 'rejects absent, duplicate or unpinned versions before installing' {
            $pin = '<PackageVersion Include="Aspire.Hosting.AppHost" Version="17.0.2" />'
            foreach ($entry in @('', ($pin + $pin), $pin.Replace('17.0.2', '17.*'))) {
                "<Project><ItemGroup>$entry</ItemGroup></Project>" | Set-Content (Join-Path $repo 'Directory.Packages.props')
                { Initialize-RepositoryAspire -RepoRoot $repo } | Should -Throw '*one pinned Aspire.Hosting.AppHost version*'
            }
            Should -Invoke Invoke-RepositoryProcess -Times 0
        }

        It 'stops before restore and build if <Problem> despite a cached CLI' -ForEach @(
            @{ Problem = 'setup fails'; ErrorPattern = '*setup failed*exit code 6*' }
            @{ Problem = 'the bundle is missing'; ErrorPattern = '*Missing or mismatched Aspire bundle*' }
            @{ Problem = 'the marker is stale'; ErrorPattern = '*Missing or mismatched Aspire bundle*' }
            @{ Problem = 'DCP is missing'; ErrorPattern = '*bundle executable*dcp*' }
            @{ Problem = 'the dashboard is empty'; ErrorPattern = '*bundle executable*Aspire.Dashboard*' }
        ) {
            $null = New-Item -Path $cli -ItemType File -Force
            if ($Problem -ne 'the bundle is missing') {
                $null = New-Item -Path $dashboard -ItemType File -Force
                if ($Problem -ne 'DCP is missing') { New-TestAspireExecutable $dcp }
                if ($Problem -ne 'the dashboard is empty') { New-TestAspireExecutable $dashboard }
                $version = if ($Problem -eq 'the marker is stale') { '17.0.1' } else { '17.0.2+test' }
                Set-Content -LiteralPath $marker -Value "$version|100|123"
            }
            $oldHome = $env:ASPIRE_HOME
            Mock Invoke-RepositoryProcess {
                if ($Problem -eq 'setup fails') {
                    # Exercise the real native exit-code handling while keeping Aspire offline.
                    & $nativeProcess -FilePath pwsh -Arguments @('-NoProfile', '-Command', 'exit 6')
                }
            } -ParameterFilter { $Arguments[0] -eq 'setup' }
            Mock Invoke-SolutionBuild {}
            { Invoke-SpringValidation -RepoRoot $repo } | Should -Throw $ErrorPattern
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.status | Should -Be FAIL
            $result.phase | Should -Be tooling
            $result.error | Should -BeLike $ErrorPattern
            $result.passed | Should -Be 0
            $env:ASPIRE_HOME | Should -Be $oldHome
            Should -Invoke Invoke-SolutionBuild -Times 0
            Should -Invoke Invoke-RepositoryProcess -Times 0 -ParameterFilter { $Arguments[0] -in @('tool', 'restore', 'test') }
        }

        It 'checks prerequisites without building, installing, or launching anything' {
            Invoke-SpringValidation -RepoRoot $repo -Doctor
            Should -Invoke Invoke-RepositoryProcess -Times 2 -Exactly
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.status | Should -Be READY
            $result.passed | Should -Be 0
        }

        It 'normalizes case-insensitive choices for case-sensitive project paths' {
            Invoke-SpringValidation -RepoRoot $repo -TestLevel l3 -Suite smoke -Doctor
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.testLevel | Should -BeExactly 'L3'
            $result.suite | Should -BeExactly 'Smoke'
            $result.project.EndsWith('Spring.L3Tests.csproj', [StringComparison]::Ordinal) | Should -BeTrue
        }

        It 'fails on inaccessible Docker and preserves the failed phase and environment' {
            $originalPath = $env:PATH
            $originalLocation = (Get-Location).Path
            Mock Invoke-RepositoryProcess { throw 'Docker unavailable' } -ParameterFilter { $FilePath -eq 'docker' }
            { Invoke-SpringValidation -RepoRoot $repo } | Should -Throw '*Docker unavailable*'
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.status | Should -Be FAIL
            $result.phase | Should -Be prerequisites
            $env:PATH | Should -BeExactly $originalPath
            (Get-Location).Path | Should -BeExactly $originalLocation
        }

        It 'rejects Windows containers' {
            Mock Invoke-RepositoryProcess { 'windows' } -ParameterFilter { $FilePath -eq 'docker' }
            { Invoke-SpringValidation -RepoRoot $repo -Doctor } | Should -Throw '*Linux containers*'
        }

        It 'stops on a failed build and restores process environment' {
            $originalPath = $env:PATH
            $originalArtifacts = $env:SPRING_TEST_ARTIFACTS
            $oldCli = $env:AspireCliPath
            $oldBundle = $env:AspireCliBundlePath
            $oldHome = $env:ASPIRE_HOME
            Mock Invoke-SolutionBuild {
                $env:AspireCliPath | Should -BeExactly $cli
                $env:AspireCliBundlePath | Should -BeExactly $bundle
                $env:ASPIRE_HOME | Should -BeExactly $aspireHome
                Test-Path -LiteralPath $marker | Should -BeTrue
                throw 'Build failed'
            }
            { Invoke-SpringValidation -RepoRoot $repo } | Should -Throw '*Build failed*'
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.phase | Should -Be build
            $result.status | Should -Be FAIL
            Should -Invoke Invoke-RepositoryProcess -Times 0 -ParameterFilter { $Arguments[0] -eq 'test' }
            $env:PATH | Should -BeExactly $originalPath
            $env:SPRING_TEST_ARTIFACTS | Should -BeExactly $originalArtifacts
            $env:AspireCliPath | Should -Be $oldCli
            $env:AspireCliBundlePath | Should -Be $oldBundle
            $env:ASPIRE_HOME | Should -Be $oldHome
        }

        It 'rejects a mismatched cached Aspire CLI before building' {
            $null = New-Item -Path $cli -ItemType File -Force
            Mock Invoke-RepositoryProcess { '17.0.1' } -ParameterFilter { $FilePath -like '*aspire*' }
            Mock Invoke-SolutionBuild {}
            { Invoke-SpringValidation -RepoRoot $repo } | Should -Throw '*Expected Aspire CLI 17.0.2*found 17.0.1*'
            Should -Invoke Invoke-RepositoryProcess -Times 0 -ParameterFilter { $Arguments[0] -in @('tool', 'setup', 'restore', 'test') }
            Should -Invoke Invoke-SolutionBuild -Times 0
        }

        It 'preserves separate evidence directories for successive runs' {
            Invoke-SpringValidation -RepoRoot $repo -Doctor
            Invoke-SpringValidation -RepoRoot $repo -Doctor
            @(Get-ChildItem $repo -Recurse -Filter summary.json).Count | Should -Be 2
        }

        It 'builds and runs <TestLevel> <Suite> with isolated tooling and strict results' -TestCases @(
            @{ TestLevel = 'L3'; Suite = 'Smoke' }; @{ TestLevel = 'L3'; Suite = 'Full' }; @{ TestLevel = 'L2'; Suite = 'Full' }
        ) {
            param($TestLevel, $Suite)
            $target = Join-Path $repo "samples/Spring/Spring.${TestLevel}Tests/bin"
            $null = New-Item -ItemType Directory -Path $target -Force
            if ($TestLevel -eq 'L3') { '' | Set-Content (Join-Path $target 'playwright.ps1') }
            Mock Invoke-SolutionBuild {}
            Mock Invoke-RepositoryProcess {
                if ($FilePath -eq 'docker') { return 'linux' }
                if ($Arguments[0] -eq '--version') { return $(if ($FilePath -eq 'dotnet') { '11.0.101' } else { '17.0.2+test' }) }
                if ($Arguments[0] -eq 'msbuild') { return Join-Path (Split-Path $Arguments[1]) 'bin' }
                if ($Arguments[0] -eq 'test') {
                    $directory = $Arguments[[array]::IndexOf($Arguments, '--results-directory') + 1]
                    '<TestRun><ResultSummary outcome="Completed"><Counters total="1" passed="1" executed="1"/></ResultSummary></TestRun>' |
                        Set-Content (Join-Path $directory 'spring.trx')
                }
            }
            $originalBrowsers = $env:PLAYWRIGHT_BROWSERS_PATH
            Invoke-SpringValidation -RepoRoot $repo -TestLevel $TestLevel -Suite $Suite -InstallBrowserDependencies
            $result = Get-Content (Get-ChildItem $repo -Recurse -Filter summary.json).FullName -Raw | ConvertFrom-Json
            $result.status | Should -Be PASS
            $result.passed | Should -Be 1
            $result.testLevel | Should -Be $TestLevel
            $result.suite | Should -Be $Suite
            $result.project | Should -Be (Join-Path $repo "samples/Spring/Spring.${TestLevel}Tests/Spring.${TestLevel}Tests.csproj")
            Should -Invoke Invoke-SolutionBuild -Times 1 -Exactly -ParameterFilter {
                $WarnAsError -and $NoRestore -and $SolutionPath.EndsWith("Spring.${TestLevel}Tests.csproj")
            }
            Should -Invoke Invoke-RepositoryProcess -Times 1 -ParameterFilter { $Arguments -contains '--locked-mode' }
            $browserCalls = if ($TestLevel -eq 'L3') { 1 } else { 0 }
            Should -Invoke Invoke-RepositoryProcess -Times $browserCalls -Exactly -ParameterFilter { $Arguments -contains '--with-deps' -and $Arguments -contains 'chromium' }
            Should -Invoke Invoke-RepositoryProcess -Times $browserCalls -Exactly -ParameterFilter { $Arguments[0] -eq 'msbuild' }
            Should -Invoke Invoke-RepositoryProcess -Times 1 -ParameterFilter {
                $Arguments[0] -eq 'test' -and $Arguments -contains '--no-build' -and
                $Arguments -contains '--minimum-expected-tests' -and
                $Arguments[[array]::IndexOf($Arguments, '--minimum-expected-tests') + 1] -eq '1' -and
                $Arguments -contains '--report-xunit-trx' -and $Arguments -contains '--timeout' -and
                $Arguments[[array]::IndexOf($Arguments, '--timeout') + 1] -eq '15m'
            }
            $filterCalls = if ($Suite -eq 'Smoke') { 1 } else { 0 }
            Should -Invoke Invoke-RepositoryProcess -Times $filterCalls -Exactly -ParameterFilter { $Arguments -contains 'Category=Smoke' }
            $env:PLAYWRIGHT_BROWSERS_PATH | Should -BeExactly $originalBrowsers
        }

        It 'rejects a nonexistent L2 smoke suite before running tools' {
            { Invoke-SpringValidation -RepoRoot $repo -TestLevel L2 -Suite Smoke } | Should -Throw '*smoke journeys are L3*'
            Should -Invoke Invoke-RepositoryProcess -Times 0
        }

        It 'rejects zero, skipped, failed, or aborted test runs: <Outcome>/<Total>/<Passed>/<Executed>' -TestCases @(
            @{ Outcome = 'Completed'; Total = 0; Passed = 0; Executed = 0 }
            @{ Outcome = 'Completed'; Total = 2; Passed = 1; Executed = 1 }
            @{ Outcome = 'Failed'; Total = 2; Passed = 1; Executed = 2 }
            @{ Outcome = 'Aborted'; Total = 1; Passed = 1; Executed = 1 }
        ) {
            param($Outcome, $Total, $Passed, $Executed)
            $trx = Join-Path $repo 'spring.trx'
            "<TestRun><ResultSummary outcome='$Outcome'><Counters total='$Total' passed='$Passed' executed='$Executed'/></ResultSummary></TestRun>" | Set-Content $trx
            { Get-SpringTestResult -Path $trx } | Should -Throw '*completed run*'
        }

        It 'requires a result file and valid XML' {
            $trx = Join-Path $repo 'spring.trx'
            { Get-SpringTestResult -Path $trx } | Should -Throw
            '<TestRun>' | Set-Content $trx
            { Get-SpringTestResult -Path $trx } | Should -Throw
        }

        It 'returns the count from a completed passing run' {
            $trx = Join-Path $repo 'spring.trx'
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary outcome="Completed"><Counters total="2" passed="2" executed="2"/></ResultSummary></TestRun>' | Set-Content $trx
            Get-SpringTestResult -Path $trx | Should -Be 2
        }
    }
}
