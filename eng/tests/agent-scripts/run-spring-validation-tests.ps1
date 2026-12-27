#!/usr/bin/env pwsh
[CmdletBinding()]
param([switch]$PassThru)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../src/agent-scripts/RepositoryPester.ps1')
Import-Module -Name (Resolve-RepositoryPesterManifest -RequiredVersion 6.3.0) -ErrorAction Stop
$result = Invoke-Pester -Path (Join-Path $PSScriptRoot 'SpringValidation.Tests.ps1') -PassThru
if ($result.PassedCount -eq 0) { throw 'Spring validation runner did not execute any passing tests.' }
if ($PassThru) { return $result }
if ($result.FailedCount -gt 0 -or $result.PassedCount -eq 0) { exit 1 }
exit 0
