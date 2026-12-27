#!/usr/bin/env pwsh

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-RepositoryPesterManifest {
    param([Parameter(Mandatory)][version]$RequiredVersion, [switch]$Optional)

    # ModuleVersion omits prerelease labels. Select the manifest before importing any module code.
    foreach ($module in Get-Module -ListAvailable -Name Pester -ErrorAction Stop) {
        if ($module.Version -ne $RequiredVersion -or $module.Path -notlike '*.psd1') { continue }
        $data = $module.PrivateData
        if ($data -is [System.Collections.IDictionary] -and $data['PSData'] -is [System.Collections.IDictionary] -and
            $data['PSData']['Prerelease']) { continue }
        return $module.Path
    }
    if (-not $Optional) { throw "The stable release of Pester $RequiredVersion is required." }
}
