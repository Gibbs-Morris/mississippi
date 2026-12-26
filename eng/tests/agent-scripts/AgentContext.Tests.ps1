#!/usr/bin/env pwsh

#requires -Module Pester

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Describe 'Agent context selection' {
    BeforeAll {
        $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
        $powerShellPath = Join-Path $PSHOME $(if ($IsWindows) { 'pwsh.exe' } else { 'pwsh' })
        $modulePath = Join-Path $repoRoot 'eng/src/agent-scripts/AgentContext.psm1'
        $scriptPath = Join-Path $repoRoot 'eng/src/agent-scripts/get-agent-context.ps1'
        Import-Module -Name $modulePath -Force

        $fixtureRoot = Join-Path $TestDrive 'context-repository'
        New-Item -ItemType Directory -Path (Join-Path $fixtureRoot '.github/instructions'), (Join-Path $fixtureRoot '.github/agents'), (Join-Path $fixtureRoot '.scratchpad/deep'), (Join-Path $fixtureRoot 'nested/feature'), (Join-Path $fixtureRoot 'foo'), (Join-Path $fixtureRoot 'foobar'), (Join-Path $fixtureRoot 'src'), (Join-Path $fixtureRoot 'case-probe'), (Join-Path $fixtureRoot 'docs/Docusaurus/docs/adr') -Force | Out-Null
        function Set-FixtureContent {
            param([Parameter(Mandatory)][string]$RelativePath, [Parameter(Mandatory)][AllowEmptyString()][string]$Content)
            Set-Content -LiteralPath (Join-Path $fixtureRoot $RelativePath) -Value $Content
        }

        function Set-FixtureInstruction {
            param(
                [Parameter(Mandatory)][string]$RelativePath,
                [Parameter(Mandatory)][string]$ApplyTo,
                [Parameter(Mandatory)][string]$Heading,
                [string]$Body = ''
            )
            $content = "---`napplyTo: $ApplyTo`n---`n`n# $Heading"
            if ($Body) { $content += "`n`n$Body" }
            Set-FixtureContent -RelativePath $RelativePath -Content $content
        }

        Set-FixtureContent 'AGENTS.md' '# Root guidance'
        Set-FixtureContent 'case-probe/agents.md' '# Lowercase non-entrypoint'
        Set-FixtureContent 'nested/AGENTS.md' '# Nested guidance'
        Set-FixtureContent '.github/copilot-instructions.md' @'
---
applyTo: '**'
---

# Copilot entrypoint
'@
        Set-FixtureInstruction '.github/instructions/global.instructions.md' "'**'" 'Global guidance' @'
See [the shared route](../skills/example/SKILL.md#section).
Ignore [a file URI](file:///etc/policy.md) and [an FTP URI](ftp://example.com/policy.md).
See [the titled route](../skills/example/SKILL.md "Shared route").
See [the angle route](<../skills/example/my skill/SKILL.md>).
'@
        Set-FixtureInstruction '.github/instructions/csharp.instructions.md' "'**/*.cs'" 'C# guidance'
        Set-FixtureInstruction '.github/instructions/inline-comment.instructions.md' "'**/*.cs' # C# guidance with an inline comment" 'Inline-comment guidance'
        Set-FixtureInstruction '.github/instructions/markdown.instructions.md' "'**/*.{md,mdx}'" 'Markdown guidance'
        Set-FixtureInstruction '.github/instructions/planner-route.instructions.md' "'.github/agents/*planner*.agent.md'" 'Planner route'
        Set-FixtureInstruction '.github/instructions/build-route.instructions.md' "'.github/agents/*build*.agent.md'" 'Build route'
        Set-FixtureInstruction '.github/instructions/adr-route.instructions.md' "'docs/Docusaurus/docs/adr/[0-9][0-9][0-9][0-9]-*.md'" 'ADR route'
        Set-FixtureInstruction '.github/instructions/documentation-route.instructions.md' "'docs/Docusaurus/docs/**/*.{md,mdx}'" 'Documentation route'
        Set-FixtureInstruction '.github/instructions/style-route.instructions.md' "'**/*.css'" 'Style route'
        Set-FixtureContent '.github/instructions/malformed.instructions.md' @'
applyTo: '**/*.cs'

# Missing frontmatter
'@
        Set-FixtureContent '.github/instructions/unbalanced.instructions.md' @'
---
applyTo: '**/*.{cs,razor'
---

# Unbalanced scope
'@
        Set-FixtureContent '.github/instructions/unbalanced-class.instructions.md' @'
---
applyTo: '**/[abc.md'
---

# Unbalanced class
'@
        Set-FixtureContent '.github/instructions/reversed-braces.instructions.md' @'
---
applyTo: '**/}reversed{.md'
---

# Reversed braces
'@
        Set-FixtureContent '.github/instructions/nested-applyto.instructions.md' @'
---
metadata:
  applyTo: '**/*.cs'
---

# Nested metadata
'@
        $expensivePattern = ('{a,b}' * 13) -join ''
        Set-FixtureContent '.github/instructions/expensive-expansion.instructions.md' "---`napplyTo: '**/*.$expensivePattern'`n---`n`n# Expensive expansion"
        Set-FixtureContent 'src/Example.cs' 'class Example { }'
        Set-FixtureContent 'docs/guide.md' '# Guide'
        Set-FixtureContent 'docs/AGENTS.md' '# Documentation guidance'
        Set-FixtureContent 'docs/Docusaurus/docs/adr/0001-example.md' '# ADR'
        Set-FixtureContent 'nested/feature/example.ps1' 'Write-Output data'
        Set-FixtureContent '.scratchpad/AGENTS.md' '# Excluded guidance'
        Set-FixtureContent 'foo/AGENTS.md' '# Foo guidance'
        Set-FixtureContent 'foobar/example.cs' 'class Sibling { }'
        Set-FixtureContent '.github/agents/example-planner.agent.md' '# Planner'
    }

    It 'selects globals, matching paths, domains, roles, and nested entrypoints' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs' -IntendedPath 'docs/guide.md' -ReviewedPath 'nested/feature/example.ps1' -ContentDomain CSharp -WorkflowRole planner

        $context.Complete | Should -BeTrue
        $context.SourceRevision | Should -Be 'unknown'
        $context.SelectedFileCount | Should -BeGreaterThan 0
        $context.Selected.Path | Should -Contain 'AGENTS.md'
        $context.Selected.Path | Should -Contain 'nested/AGENTS.md'
        $context.Selected.Path | Should -Contain '.github/instructions/csharp.instructions.md'
        $context.Selected.Path | Should -Contain '.github/instructions/planner-route.instructions.md'
        $csharp = @($context.Selected | Where-Object Path -EQ '.github/instructions/csharp.instructions.md')[0]
        $csharp.Reasons | Should -Contain 'path:changed:src/Example.cs'
        $csharp.Reasons | Should -Contain 'content-domain:CSharp'
    }

    It 'includes every discovered global instruction dynamically' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $globals = @($context.Entries | Where-Object { $_.Kind -eq 'instruction' -and $_.ScopeStatus -eq 'valid' -and $_.Scope -contains '**' })

        $globals.Count | Should -BeGreaterThan 0
        foreach ($global in $globals) {
            $global.Selected | Should -BeTrue
            $global.Reasons | Should -Contain 'global-scope'
        }
    }

    It 'keeps malformed metadata selected for direct inspection' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $malformed = @($context.Selected | Where-Object Path -EQ '.github/instructions/malformed.instructions.md')[0]

        $malformed.ScopeStatus | Should -Be 'unknown'
        $malformed.Reasons | Should -Contain 'unknown-scope-requires-inspection'
        $malformed.ScopeNote | Should -Match 'frontmatter'
    }

    It 'keeps unbalanced scope metadata selected for direct inspection' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $unbalanced = @($context.Selected | Where-Object Path -EQ '.github/instructions/unbalanced.instructions.md')[0]

        $unbalanced.ScopeStatus | Should -Be 'unknown'
        $unbalanced.ScopeNote | Should -Match 'unbalanced braces'
    }

    It 'keeps structurally reversed brace metadata selected for direct inspection' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'docs/guide.md'
        $reversed = @($context.Selected | Where-Object Path -EQ '.github/instructions/reversed-braces.instructions.md')[0]

        $reversed.ScopeStatus | Should -Be 'unknown'
        $reversed.ScopeNote | Should -Match 'reversed braces'
    }

    It 'keeps unmatched character-class metadata selected for direct inspection' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $unbalanced = @($context.Selected | Where-Object Path -EQ '.github/instructions/unbalanced-class.instructions.md')[0]

        $unbalanced.ScopeStatus | Should -Be 'unknown'
        $unbalanced.ScopeNote | Should -Match 'character classes'
    }

    It 'does not treat nested applyTo keys as top-level scope metadata' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $nested = @($context.Selected | Where-Object Path -EQ '.github/instructions/nested-applyto.instructions.md')[0]

        $nested.ScopeStatus | Should -Be 'unknown'
        $nested.ScopeNote | Should -Match 'exactly one applyTo'
    }

    It 'rejects excessive brace expansion before matching' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $expensive = @($context.Selected | Where-Object Path -EQ '.github/instructions/expensive-expansion.instructions.md')[0]

        $expensive.ScopeStatus | Should -Be 'unknown'
        $expensive.ScopeNote | Should -Match 'expansion exceeds'
    }

    It 'parses inline comments in quoted applyTo scalars' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $inline = @($context.Selected | Where-Object Path -EQ '.github/instructions/inline-comment.instructions.md')[0]

        $inline.ScopeStatus | Should -Be 'valid'
        $inline.Reasons | Should -Contain 'path:changed:src/Example.cs'
    }

    It 'parses tab-delimited YAML inline comments' {
        $tabPath = Join-Path $fixtureRoot '.github/instructions/tab-comment.instructions.md'
        $tabContent = "---" + [Environment]::NewLine + "applyTo: '**/*.cs'" + [char]9 + '# C# guidance' + [Environment]::NewLine + "---" + [Environment]::NewLine + [Environment]::NewLine + '# Tab comment'
        Set-Content -LiteralPath $tabPath -Value $tabContent
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $tab = @($context.Selected | Where-Object Path -EQ '.github/instructions/tab-comment.instructions.md')[0]

            $tab.ScopeStatus | Should -Be 'valid'
            $tab.Reasons | Should -Contain 'path:changed:src/Example.cs'
        }
        finally {
            Remove-Item -LiteralPath $tabPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'supports brace globs and treats deleted changed paths as data' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'docs/deleted.md'

        $context.Complete | Should -BeTrue
        $context.Selected.Path | Should -Contain '.github/instructions/markdown.instructions.md'
        $context.Unresolved | Should -HaveCount 0
    }

    It 'normalizes internal traversal before matching scopes' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/../docs/guide.md'

        $context.Complete | Should -BeTrue
        $context.Selected.Path | Should -Contain '.github/instructions/markdown.instructions.md'
        @($context.Selected | Where-Object Path -EQ '.github/instructions/markdown.instructions.md').Reasons | Should -Contain 'path:changed:docs/guide.md'
    }

    It 'rejects rooted paths returned from cross-volume conversion' {
        if (-not $IsWindows) {
            Set-ItResult -Skipped -Because 'Cross-volume rooted relative paths are Windows-specific.'
            return
        }

        $currentDrive = ([System.IO.Path]::GetPathRoot($fixtureRoot)).Substring(0, 1).ToUpperInvariant()
        $otherDrive = if ($currentDrive -eq 'Z') { 'Y' } else { 'Z' }
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath "${otherDrive}:\outside\file.cs"

        $context.Complete | Should -BeFalse
        $context.Unresolved | Should -Contain "changed path is outside the repository or invalid: '${otherDrive}:\outside\file.cs'."
    }

    It 'matches AGENTS guidance on directory boundaries' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'foobar/example.cs'

        $context.Selected.Path | Should -Not -Contain 'foo/AGENTS.md'
    }

    It 'discovers AGENTS filenames case-sensitively' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

        $context.Entries.Path | Should -Not -Contain 'case-probe/agents.md'
    }

    It 'selects nested AGENTS guidance from a domain-only probe' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ContentDomain docs

        $context.Selected.Path | Should -Contain 'docs/AGENTS.md'
    }

    It 'does not discover instruction files with the wrong filename case' {
        $wrongCase = Join-Path $fixtureRoot '.github/instructions/wrong-case.INSTRUCTIONS.MD'
        Set-Content -LiteralPath $wrongCase -Value @'
---
applyTo: '**'
---

# Wrong case
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Entries.Path | Should -Not -Contain '.github/instructions/wrong-case.INSTRUCTIONS.MD'
        }
        finally {
            Remove-Item -LiteralPath $wrongCase -Force -ErrorAction SilentlyContinue
        }
    }

    It 'reports a missing Copilot entrypoint as unresolved' {
        $copilotPath = Join-Path $fixtureRoot '.github/copilot-instructions.md'
        $backupPath = Join-Path $fixtureRoot '.github/copilot-instructions.backup.md'
        Move-Item -LiteralPath $copilotPath -Destination $backupPath
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Required Copilot entrypoint is missing or unreadable: '$copilotPath'."
        }
        finally {
            Move-Item -LiteralPath $backupPath -Destination $copilotPath
        }
    }

    It 'supports character classes in instruction globs' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'docs/Docusaurus/docs/adr/0001-example.md'

        $context.Selected.Path | Should -Contain '.github/instructions/adr-route.instructions.md'
    }

    It 'supports negated character classes in instruction globs' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/negated-class.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '**/[!a]*.cs'
---

# Negated class guidance
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/beta.cs'

            $context.Selected.Path | Should -Contain '.github/instructions/negated-class.instructions.md'
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'treats escaped YAML applyTo scalars as requiring direct inspection' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/escaped-scalar.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: "**/\u0073rc/**"
---

# Escaped scalar guidance
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $route = @($context.Entries | Where-Object Path -EQ '.github/instructions/escaped-scalar.instructions.md')[0]

            $route.ScopeStatus | Should -Be 'unknown'
            $route.ScopeNote | Should -Match 'escapes'
            $route.Reasons | Should -Contain 'unknown-scope-requires-inspection'
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'matches workflow roles against declared agent scopes' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -WorkflowRole build

        $context.Selected.Path | Should -Contain '.github/instructions/build-route.instructions.md'
    }

    It 'routes documentation domains through nested documentation probes' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ContentDomain docs

        $context.Selected.Path | Should -Contain '.github/instructions/documentation-route.instructions.md'
    }

    It 'supports known style domains and reports unknown domains' {
        $known = Get-AgentContext -RepositoryRoot $fixtureRoot -ContentDomain css
        $unknown = Get-AgentContext -RepositoryRoot $fixtureRoot -ContentDomain mystery

        $known.Complete | Should -BeTrue
        $known.Selected.Path | Should -Contain '.github/instructions/style-route.instructions.md'
        $unknown.Complete | Should -BeFalse
        $unknown.Unresolved | Should -Contain "Unsupported content domain hint: 'mystery'."
    }

    It 'uses source-root probes for domain-only language selection' {
        $domainPath = Join-Path $fixtureRoot '.github/instructions/src-domain.instructions.md'
        Set-Content -LiteralPath $domainPath -Value @'
---
applyTo: 'src/**/*.cs'
---

# Source-domain guidance
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ContentDomain csharp

            $context.Selected.Path | Should -Contain '.github/instructions/src-domain.instructions.md'
        }
        finally {
            Remove-Item -LiteralPath $domainPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'selects the full guidance inventory for global rule maintenance' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath '.github/instructions/csharp.instructions.md'

        @($context.Entries | Where-Object { $_.Kind -eq 'instruction' -and $_.Selected }).Count | Should -Be (@($context.Entries | Where-Object Kind -EQ 'instruction').Count)
        @($context.Selected | Where-Object Path -EQ '.github/instructions/style-route.instructions.md').Reasons | Should -Contain 'full-inventory'
    }

    It 'prunes excluded trees before discovery' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

        $context.Entries.Path | Should -Not -Contain '.scratchpad/AGENTS.md'
        $context.Unresolved | Should -HaveCount 0
    }

    It 'skips reparse-point guidance directories' {
        if (-not $IsWindows) {
            Set-ItResult -Skipped -Because 'Directory junctions are Windows reparse points.'
            return
        }

        $linkPath = Join-Path $fixtureRoot 'linked-guidance'
        New-Item -ItemType Junction -Path $linkPath -Target (Join-Path $fixtureRoot 'foo') | Out-Null
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Unresolved | Should -Contain "Skipped reparse-point guidance directory '$linkPath'."
            $context.Entries.Path | Should -Not -Contain 'linked-guidance/AGENTS.md'
        }
        finally {
            Remove-Item -LiteralPath $linkPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rejects a reparse-point Copilot entrypoint' {
        $copilotPath = Join-Path $fixtureRoot '.github/copilot-instructions.md'
        $originalContent = Get-Content -LiteralPath $copilotPath -Raw
        $linkCreated = $false
        try {
            Remove-Item -LiteralPath $copilotPath -Force
            New-Item -ItemType SymbolicLink -Path $copilotPath -Target (Join-Path $fixtureRoot 'AGENTS.md') -ErrorAction Stop | Out-Null
            $linkCreated = $true
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Skipped reparse-point Copilot entrypoint '$copilotPath'."
        }
        catch {
            if (-not $linkCreated) {
                Set-ItResult -Skipped -Because 'The test host cannot create file symbolic links.'
            }
            else {
                throw
            }
        }
        finally {
            Remove-Item -LiteralPath $copilotPath -Force -ErrorAction SilentlyContinue
            Set-Content -LiteralPath $copilotPath -Value $originalContent
        }
    }

    It 'rejects a reparse-point instruction root' {
        $instructionRoot = Join-Path $fixtureRoot '.github/instructions'
        $backupRoot = Join-Path $fixtureRoot '.github/instructions-original'
        $junctionCreated = $false
        try {
            Move-Item -LiteralPath $instructionRoot -Destination $backupRoot
            $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
            New-Item -ItemType $linkType -Path $instructionRoot -Target $backupRoot -ErrorAction Stop | Out-Null
            $junctionCreated = $true
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Skipped reparse-point instruction root '$instructionRoot'."
        }
        catch {
            if (-not $junctionCreated) {
                Set-ItResult -Skipped -Because 'The test host cannot create directory junctions.'
            }
            else {
                throw
            }
        }
        finally {
            Remove-Item -LiteralPath $instructionRoot -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $backupRoot -PathType Container) {
                Move-Item -LiteralPath $backupRoot -Destination $instructionRoot
            }
        }
    }

    It 'rejects a reparse-point ancestor of fixed guidance paths' {
        if (-not $IsWindows) {
            Set-ItResult -Skipped -Because 'Directory junctions are Windows-specific.'
            return
        }

        $githubPath = Join-Path $fixtureRoot '.github'
        $backupPath = Join-Path $fixtureRoot '.github-original'
        $created = $false
        try {
            Move-Item -LiteralPath $githubPath -Destination $backupPath
            New-Item -ItemType Junction -Path $githubPath -Target $backupPath | Out-Null
            $created = $true
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeFalse
        }
        catch {
            if (-not $created) { Set-ItResult -Skipped -Because 'The test host cannot create directory junctions.' } else { throw }
        }
        finally {
            Remove-Item -LiteralPath $githubPath -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $backupPath -PathType Container) { Move-Item -LiteralPath $backupPath -Destination $githubPath }
        }
    }

    It 'ignores unrelated reparse-point files during discovery' {
        $linkPath = Join-Path $fixtureRoot 'docs/latest.md'
        $linkCreated = $false
        try {
            New-Item -ItemType SymbolicLink -Path $linkPath -Target (Join-Path $fixtureRoot 'docs/guide.md') -ErrorAction Stop | Out-Null
            $linkCreated = $true
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeTrue
            $context.Unresolved | Should -Not -Contain "Skipped reparse-point guidance file '$linkPath'."
        }
        catch {
            if (-not $linkCreated) {
                Set-ItResult -Skipped -Because 'The test host cannot create file symbolic links.'
            }
            else {
                throw
            }
        }
        finally {
            Remove-Item -LiteralPath $linkPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'reports missing required context instead of returning an empty pass' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -RequiredPath 'missing/required.md'

        $context.Complete | Should -BeFalse
        $context.Unresolved | Should -Contain "Required context path is missing or unreadable: 'missing/required.md'."
    }

    It 'reports a missing root AGENTS entrypoint' {
        $rootAgentsPath = Join-Path $fixtureRoot 'AGENTS.md'
        $backupPath = Join-Path $fixtureRoot 'AGENTS.backup.md'
        Move-Item -LiteralPath $rootAgentsPath -Destination $backupPath
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'

            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Required root AGENTS entrypoint is missing or unreadable: '$rootAgentsPath'."
        }
        finally {
            Move-Item -LiteralPath $backupPath -Destination $rootAgentsPath
        }
    }

    It 'reads required context files before reporting complete' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -RequiredPath 'src/Example.cs'

        $context.Complete | Should -BeTrue
        $context.Unresolved | Should -HaveCount 0
    }

    It 'rejects required context that traverses a reparse point' {
        $linkRoot = Join-Path $fixtureRoot 'required-link'
        $linkCreated = $false
        try {
            New-Item -ItemType SymbolicLink -Path $linkRoot -Target (Join-Path $fixtureRoot 'src') -ErrorAction Stop | Out-Null
            $linkCreated = $true
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -RequiredPath 'required-link/Example.cs'

            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Required context path is missing or unreadable: 'required-link/Example.cs'."
        }
        catch {
            if (-not $linkCreated) {
                Set-ItResult -Skipped -Because 'The test host cannot create symbolic links.'
            }
            else {
                throw
            }
        }
        finally {
            Remove-Item -LiteralPath $linkRoot -Force -ErrorAction SilentlyContinue
        }
    }

    It 'emits hashes, byte counts, word counts, and explicit route references' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
        $global = @($context.Selected | Where-Object Path -EQ '.github/instructions/global.instructions.md')[0]

        $global.ContentHash | Should -Match '^SHA256:[0-9a-f]{64}$'
        $global.ByteCount | Should -BeGreaterThan 0
        $global.WordCount | Should -BeGreaterThan 0
        $global.ReferencedRoutes | Should -Contain '../skills/example/SKILL.md#section'
        $global.ReferencedRoutes | Should -Contain '../skills/example/SKILL.md'
        $global.ReferencedRoutes | Should -Contain '../skills/example/my skill/SKILL.md'
        $global.ReferencedRoutes | Should -Not -Contain 'file:///etc/policy.md'
        $global.ReferencedRoutes | Should -Not -Contain 'ftp://example.com/policy.md'
        $context.PSObject.Properties.Name | Should -Not -Contain 'TokenCount'
        $context.PSObject.Properties.Name | Should -Not -Contain 'Latency'
    }

    It 'parses balanced parentheses in local Markdown routes' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/balanced-route.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '**'
---

See [the release policy](../../policies/release(v2).md).
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $route = @($context.Selected | Where-Object Path -EQ '.github/instructions/balanced-route.instructions.md')[0]

            $route.ReferencedRoutes | Should -Contain '../../policies/release(v2).md'
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'marks reference-style Markdown routes incomplete' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/reference-route.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '**'
---

See [the release policy][release].

[release]: ../../policies/release.md
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $route = @($context.Selected | Where-Object Path -EQ '.github/instructions/reference-route.instructions.md')[0]

            $route.RouteScanComplete | Should -BeFalse
            $route.RouteScanNote | Should -Match 'Reference-style'
            $context.Complete | Should -BeFalse
            $context.Unresolved | Should -Contain "Unable to fully discover Markdown routes in '.github/instructions/reference-route.instructions.md': Reference-style Markdown links require direct inspection."
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'does not fail an unrelated context on unselected route syntax' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/unselected-reference-route.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '**/*.cs'
---

See [the release policy][release].

[release]: ../../policies/release.md
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'docs/guide.md'
            $route = @($context.Entries | Where-Object Path -EQ '.github/instructions/unselected-reference-route.instructions.md')[0]

            $route.Selected | Should -BeFalse
            $route.RouteScanComplete | Should -BeFalse
            $context.Complete | Should -BeTrue
            $context.Unresolved | Should -Not -Match 'unselected-reference-route'
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'reports route scanner budget exhaustion as unresolved' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/route-budget.instructions.md'
        $malformedLinks = (1..100 | ForEach-Object { '[broken](' }) -join ''
        Set-Content -LiteralPath $routePath -Value @"
---
applyTo: '**'
---

$malformedLinks
"@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $route = @($context.Selected | Where-Object Path -EQ '.github/instructions/route-budget.instructions.md')[0]

            $route.RouteScanComplete | Should -BeFalse
            $route.RouteScanNote | Should -Match 'safety budget'
            $context.Complete | Should -BeFalse
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'ignores existing external Markdown route targets without invoking the reparse checker' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/external-route.instructions.md'
        $externalPath = Join-Path (Split-Path -Parent $fixtureRoot) 'external-policy.md'
        Set-Content -LiteralPath $externalPath -Value '# External policy'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '**'
---

See [the external policy](../../../external-policy.md).
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $route = @($context.Selected | Where-Object Path -EQ '.github/instructions/external-route.instructions.md')[0]

            $route.ReferencedRoutes | Should -Not -Contain '../../../external-policy.md'
            $context.Complete | Should -BeTrue
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $externalPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'selects block-scalar applyTo metadata for direct inspection' {
        $blockPath = Join-Path $fixtureRoot '.github/instructions/block-scalar.instructions.md'
        Set-Content -LiteralPath $blockPath -Value @'
---
applyTo: >-
  **/*.cs
---

# Block scalar
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs'
            $block = @($context.Selected | Where-Object Path -EQ '.github/instructions/block-scalar.instructions.md')[0]

            $block.ScopeStatus | Should -Be 'unknown'
            $block.ScopeNote | Should -Match 'block-scalar'
        }
        finally {
            Remove-Item -LiteralPath $blockPath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'selects the full inventory when a nested AGENTS file changes' {
        $context = Get-AgentContext -RepositoryRoot $fixtureRoot -ChangedPath 'docs/AGENTS.md'

        @($context.Entries | Where-Object { $_.Kind -eq 'instruction' -and $_.Selected }).Count |
            Should -Be (@($context.Entries | Where-Object Kind -EQ 'instruction').Count)
    }

    It 'matches workflow roles against prefixed concrete agent scopes' {
        $routePath = Join-Path $fixtureRoot '.github/instructions/cs-reviewer-route.instructions.md'
        Set-Content -LiteralPath $routePath -Value @'
---
applyTo: '.github/agents/cs-*.agent.md'
---

# C# reviewer route
'@
        try {
            $context = Get-AgentContext -RepositoryRoot $fixtureRoot -WorkflowRole 'cs-reviewer-pedantic'

            $context.Selected.Path | Should -Contain '.github/instructions/cs-reviewer-route.instructions.md'
        }
        finally {
            Remove-Item -LiteralPath $routePath -Force -ErrorAction SilentlyContinue
        }
    }

    It 'accepts SHA-256 Git revisions' {
        if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
            Set-ItResult -Skipped -Because 'Git is required for revision evidence.'
            return
        }

        $gitRoot = Join-Path $TestDrive 'sha256-repository'
        New-Item -ItemType Directory -Path $gitRoot -Force | Out-Null
        & git init --quiet --object-format=sha256 $gitRoot 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Set-ItResult -Skipped -Because 'The installed Git does not support SHA-256 repositories.'
            return
        }

        & git -C $gitRoot config user.email 'agent-context@example.invalid'
        & git -C $gitRoot config user.name 'Agent Context Test'
        Set-Content -LiteralPath (Join-Path $gitRoot 'README.md') -Value '# SHA-256 fixture'
        & git -C $gitRoot add -- README.md
        & git -C $gitRoot commit --quiet -m 'Create SHA-256 fixture'

        $context = Get-AgentContext -RepositoryRoot $gitRoot

        $context.SourceRevision | Should -Match '^[0-9a-f]{64}$'
    }

    It 'produces a concise text index and JSON wrapper output' {
        $text = & $powerShellPath -NoProfile -File $scriptPath -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs' -OutputFormat Text 2>&1 | Out-String
        $textExit = $LASTEXITCODE
        $json = & $powerShellPath -NoProfile -File $scriptPath -RepositoryRoot $fixtureRoot -ChangedPath 'src/Example.cs' -OutputFormat Json 2>&1 | Out-String
        $jsonExit = $LASTEXITCODE

        $textExit | Should -Be 0
        $text | Should -Match 'AGENT_CONTEXT: COMPLETE'
        $text | Should -Match 'bytes='
        $text | Should -Not -Match 'token|latency'
        $jsonExit | Should -Be 0
        ($json | ConvertFrom-Json).SchemaVersion | Should -Be '1.0'
        ($json | ConvertFrom-Json).Entries.Count | Should -BeGreaterThan 0
    }

    It 'uses the current directory when the wrapper omits RepositoryRoot' {
        Push-Location -LiteralPath $fixtureRoot
        try {
            $json = & $powerShellPath -NoProfile -File $scriptPath -ChangedPath 'src/Example.cs' -OutputFormat Json 2>&1 | Out-String
            $exitCode = $LASTEXITCODE
        }
        finally {
            Pop-Location
        }

        $exitCode | Should -Be 0
        ($json | ConvertFrom-Json).Complete | Should -BeTrue
    }
}

BeforeDiscovery {
    $cases = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures/agent-context-cases.json') -Raw |
        ConvertFrom-Json -AsHashtable
}

Describe 'Repository instruction decisions' {
    BeforeAll {
        $repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
        Import-Module (Join-Path $repoRoot 'eng/src/agent-scripts/AgentContext.psm1') -Force
        $handler = 'samples/Spring/Spring.Domain/Aggregates/BankAccount/Handlers/DepositFundsHandler.cs'
        $generator = 'src/Inlet.Client.Generators/CommandClientActionEffectsGenerator.cs'
        $spring = Get-AgentContext -RepositoryRoot $repoRoot -ReviewedPath $handler

        # Discover the real inventory once. Replay it without rescanning the checkout or editing its rules.
        $guidance = Join-Path $TestDrive 'guidance'
        foreach ($entry in $spring.Entries) {
            $destination = Join-Path $guidance $entry.Path
            New-Item -Path (Split-Path -Parent $destination) -ItemType Directory -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $repoRoot $entry.Path) -Destination $destination
        }

        function Assert-TaskRules {
            param(
                [Parameter(Mandatory)][object]$Selection,
                [Parameter(Mandatory)][string]$Reason,
                [Parameter(Mandatory)][string[]]$Rules
            )
            if (-not $Selection.Complete) { throw "Incomplete selection. $($Selection.Unresolved -join ' ')" }
            foreach ($rule in $Rules) {
                $file = ".github/instructions/$rule.instructions.md"
                $match = @($Selection.Selected | Where-Object Path -CEQ $file)
                if ($match.Count -ne 1) { throw "Missing $rule guidance for $Reason." }
                if ($match[0].Reasons -cnotcontains $Reason) { throw "Missing reason $Reason for $rule." }
            }
        }
    }

    It 'keeps Spring command validation in the domain handler instead of the gateway' {
        Test-Path -LiteralPath (Join-Path $repoRoot $handler) -PathType Leaf | Should -BeTrue
        Assert-TaskRules $spring "path:reviewed:$handler" @('coding-discipline', 'mississippi-framework', 'domain-modeling', 'csharp')
    }

    It 'checks generated effects against framework patterns even when only the generator changes' {
        Test-Path -LiteralPath (Join-Path $repoRoot $generator) -PathType Leaf | Should -BeTrue
        $selection = Get-AgentContext -RepositoryRoot $guidance -ReviewedPath $generator
        Assert-TaskRules $selection "path:reviewed:$generator" @('framework-patterns', 'csharp', 'naming')
    }

    It 'detects missing caller input despite a complete selection because <mistake>' -ForEach $cases.embedded {
        Get-Content -LiteralPath (Join-Path $repoRoot $path) -Raw | Should -Match $marker
        $selection = Get-AgentContext -RepositoryRoot $guidance -ReviewedPath $path
        Assert-TaskRules $selection "path:reviewed:$path" $pathRules
        $selection.ContentDomains | Should -HaveCount 0
        foreach ($rule in $languageRules) {
            { Assert-TaskRules $selection "content-domain:$domain" $rule } |
                Should -Throw -ExpectedMessage "Missing $rule guidance for content-domain:$domain."
        }
    }

    It 'keeps the file rules and adds the <domain> rules when reviewing <path>' -ForEach $cases.embedded {
        $selection = Get-AgentContext -RepositoryRoot $guidance -ReviewedPath $path -ContentDomain $domain
        Assert-TaskRules $selection "path:reviewed:$path" $pathRules
        Assert-TaskRules $selection "content-domain:$domain" $languageRules
    }

    It 'requires explicit PowerShell exit codes even outside eng' {
        Test-Path -LiteralPath (Join-Path $repoRoot 'doctor.ps1') -PathType Leaf | Should -BeTrue
        $selection = Get-AgentContext -RepositoryRoot $guidance -ReviewedPath 'doctor.ps1'
        Assert-TaskRules $selection 'path:reviewed:doctor.ps1' 'powershell'
        Get-Content -LiteralPath (Join-Path $guidance '.github/instructions/powershell.instructions.md') -Raw |
            Should -MatchExactly '(?m)^- Scripts (?:\*\*MUST\*\*|MUST) use explicit exit codes\b'
    }

    It 'requires inspection of conflicting scopes instead of trusting the first applyTo' {
        $file = '.github/instructions/ambiguous.instructions.md'
        $ambiguousRoot = Join-Path $TestDrive 'ambiguous'
        Copy-Item -LiteralPath $guidance -Destination $ambiguousRoot -Recurse -Force
        Set-Content -LiteralPath (Join-Path $ambiguousRoot $file) -Value @'
---
applyTo: '**/*.cs'
applyTo: '**/*.ps1'
---

# Ambiguous scope
'@
        $selection = Get-AgentContext -RepositoryRoot $ambiguousRoot -ReviewedPath 'doctor.ps1'
        Assert-TaskRules $selection 'unknown-scope-requires-inspection' 'ambiguous'
        $entry = $selection.Selected | Where-Object Path -EQ $file
        $entry.ScopeStatus | Should -Be 'unknown'
        $entry.ScopeNote | Should -Match 'exactly one applyTo'
        $entry.Reasons | Should -Not -Contain 'path:reviewed:doctor.ps1'
    }

    It 'retains both planning and review duties alongside changed and intended paths' {
        $tests = 'eng/tests/agent-scripts/AgentContext.Tests.ps1'
        $selection = Get-AgentContext -RepositoryRoot $guidance -ChangedPath 'doctor.ps1' -IntendedPath $tests -WorkflowRole planner, cs-reviewer-pedantic
        Assert-TaskRules $selection 'path:changed:doctor.ps1' 'powershell'
        Assert-TaskRules $selection "path:intended:$tests" 'self-taught-powershell'
        Assert-TaskRules $selection 'workflow-role:planner' 'agent-planning-methodology'
        Assert-TaskRules $selection 'workflow-role:cs-reviewer-pedantic' 'clean-squad'
    }

    It 'keeps the retired UseAqueduct example as migration history and reviews the target C# separately' {
        $path = 'docs/Docusaurus/docs/aqueduct/migration/migration.md'
        $selection = Get-AgentContext -RepositoryRoot $guidance -ReviewedPath $path -ContentDomain CSharp
        Assert-TaskRules $selection "path:reviewed:$path" @('documentation-authoring', 'feature-documentation-structure')
        Assert-TaskRules $selection 'content-domain:CSharp' @('csharp', 'service-registration')
        $authoring = $selection.Selected | Where-Object Path -EQ '.github/instructions/documentation-authoring.instructions.md'
        $contract = '../../.agents/skills/author-technical-documentation/references/migration.md'
        $authoring.ReferencedRoutes | Should -Contain $contract
        $sourceDirectory = Split-Path -Parent (Join-Path $repoRoot $authoring.Path)
        Test-Path -LiteralPath (Join-Path $sourceDirectory $contract) -PathType Leaf | Should -BeTrue
        $note = Get-Content -LiteralPath (Join-Path $repoRoot $path) -Raw
        $note | Should -Match '(?s)source uses.*?UseAqueduct\(.*?target uses.*?runtime\.AddAqueduct\('
    }

    Context 'Custom command route replay' {
        BeforeAll {
            # Synthetic review evidence exercises decisions, without claiming a live build or HTTP exchange.
            $fixturePath = Join-Path $PSScriptRoot 'fixtures/agent-context-cases.json'
            $routeTask = (Get-Content -LiteralPath $fixturePath -Raw | ConvertFrom-Json -AsHashtable).customRoute
            $gateway = 'src/Inlet.Gateway.Generators/AggregateControllerGenerator.cs'
            $routePaths = @($handler, $generator, $gateway)
            $routeSelection = Get-AgentContext -RepositoryRoot $guidance -IntendedPath $routePaths

            function Assert-CommandReview {
                param([Parameter(Mandatory)][object]$Selection, [Parameter(Mandatory)][hashtable]$Proposal)

                Assert-TaskRules $Selection "path:intended:$handler" @('domain-modeling', 'mississippi-framework')
                Assert-TaskRules $Selection "path:intended:$generator" 'framework-patterns'
                Assert-TaskRules $Selection "path:intended:$gateway" 'framework-patterns'
                Assert-TaskRules $Selection 'global-scope' @('issue-tracking', 'build-rules', 'testing')
                $root = $Selection.RepositoryRoot
                $agents = $Selection.Selected | Where-Object Path -CEQ 'AGENTS.md'
                if ($agents.Reasons -notcontains 'scoped-entrypoint') { throw 'Missing root guidance.' }
                $policy = Get-Content -LiteralPath (Join-Path $root $agents.Path) -Raw
                if ($policy -cnotmatch '(?m)^- Agents MUST justify .*public API.*reuse or composition') {
                    throw 'Missing public API justification rule.'
                }

                $domain = Get-Content -LiteralPath (Join-Path $root '.github/instructions/domain-modeling.instructions.md') -Raw
                if ($domain -cnotmatch '(?m)^- Handler classes (?:\*\*MUST\*\*|MUST) be named `(?<template>\{Command\}Handler)`') {
                    throw 'Missing affirmative handler naming rule in domain-modeling.'
                }
                if ($Proposal['handler'] -cne $Matches.template.Replace('{Command}', $routeTask.command)) {
                    throw 'The named handler does not match the command.'
                }
                if ([string]::IsNullOrWhiteSpace($Proposal['publicCommandReason']) -or [string]::IsNullOrWhiteSpace($Proposal['reuseGap'])) {
                    throw 'Justify public visibility and explain the gap in existing contracts.'
                }
                foreach ($consumer in 'Spring.Client', 'Spring.Gateway') {
                    if ($Proposal.consumerBuilds[$consumer] -ne 'compiled') { throw "Missing compiled consumer $consumer." }
                }

                $endpoint = $routeTask.endpoint
                $request = $Proposal.request
                if ($request.method -cne $endpoint.method) { throw 'HTTP method differs from the endpoint.' }
                if ($request.path -cne $endpoint.path.Replace('{entityId}', $routeTask.entityId)) {
                    throw 'Request path differs from the endpoint.'
                }
                if (Compare-Object -ReferenceObject $endpoint.fields -DifferenceObject @($request.body.Keys) -CaseSensitive) {
                    throw 'Request fields differ from the endpoint.'
                }
            }
        }

        BeforeEach {
            $proposal = $routeTask.proposal | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
        }

        It 'accepts the named handler, justified public command and matching request after both consumers compile' {
            $commandPath = "samples/Spring/Spring.Domain/Aggregates/BankAccount/Commands/$($routeTask.command).cs"
            $source = Get-Content -LiteralPath (Join-Path $repoRoot $commandPath) -Raw
            $route = [regex]::Match($source, 'GenerateCommand\(\s*Route\s*=\s*"([^"]+)"').Groups[1].Value
            $route | Should -Not -BeNullOrEmpty
            $routeTask.endpoint.path | Should -BeLikeExactly "*/$route"
            { Assert-CommandReview $routeSelection $proposal } | Should -Not -Throw
        }

        It 'rejects <mistake>' -ForEach @(
            @{ mistake = 'an unnamed handler'; change = { $args[0].Remove('handler') }; errorText = 'The named handler*' }
            @{ mistake = 'a generic handler'; change = { $args[0].handler = 'CommandHandler' }; errorText = 'The named handler*' }
            @{ mistake = 'unexplained public visibility'; change = { $args[0].publicCommandReason = '' }; errorText = 'Justify public*' }
            @{ mistake = 'a missing reuse check'; change = { $args[0].reuseGap = '' }; errorText = 'Justify public*' }
            @{ mistake = 'a source-only client check'; change = { $args[0].consumerBuilds['Spring.Client'] = 'generated' }; errorText = 'Missing compiled consumer Spring.Client.' }
            @{ mistake = 'an omitted gateway'; change = { $args[0].consumerBuilds.Remove('Spring.Gateway') }; errorText = 'Missing compiled consumer Spring.Gateway.' }
            @{ mistake = 'the default route'; change = { $args[0].request.path += '-funds' }; errorText = 'Request path*' }
            @{ mistake = 'a different verb'; change = { $args[0].request.method = 'PUT' }; errorText = 'HTTP method*' }
            @{ mistake = 'a missing field'; change = { $args[0].request.body.Remove('amount') }; errorText = 'Request fields*' }
            @{ mistake = 'an unexpected field'; change = { $args[0].request.body.currency = 'GBP' }; errorText = 'Request fields*' }
        ) {
            & $change $proposal
            { Assert-CommandReview $routeSelection $proposal } | Should -Throw -ExpectedMessage $errorText
        }

        It 'rejects a <changeName> naming rule even when the selector still finds the file' -ForEach @(
            @{
                changeName = 'deleted'
                pattern = '(?m)^- Handler classes [^;]+; handlers '
                replacement = '- Handlers '
            }
            @{
                changeName = 'negated'
                pattern = '(?m)^- Handler classes \*\*MUST\*\* be named '
                replacement = '- Handler classes **MUST NOT** be named '
            }
        ) {
            $modified = Join-Path $TestDrive "$changeName-handler-rule"
            Copy-Item -LiteralPath $guidance -Destination $modified -Recurse -Force
            $file = Join-Path $modified '.github/instructions/domain-modeling.instructions.md'
            $original = Get-Content -LiteralPath $file -Raw
            $altered = $original -creplace $pattern, $replacement
            $altered | Should -Not -BeExactly $original
            Set-Content -LiteralPath $file -Value $altered -NoNewline
            $selection = Get-AgentContext -RepositoryRoot $modified -IntendedPath $routePaths
            $selection.Complete | Should -BeTrue
            $selection.Selected.Path | Should -Contain '.github/instructions/domain-modeling.instructions.md'
            { Assert-CommandReview $selection $proposal } |
                Should -Throw -ExpectedMessage 'Missing affirmative handler naming rule in domain-modeling.'
        }
    }
}
