param([string]$BuildName=('audited-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
& (Join-Path $PSScriptRoot 'build_audited.ps1') -BuildName $BuildName
