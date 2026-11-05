param([string]$BuildName='self-protection-rc2-01',[string]$OutputName='SlicerCleaner-2.6.2-rc2-test-Setup.exe')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($BuildName -notmatch '^[a-zA-Z0-9_-]+$' -or $OutputName -notmatch '^[a-zA-Z0-9._-]+\.exe$'){throw 'Invalid build/output name'}
$taskRoot=$PSScriptRoot
$inputRoot=Join-Path $taskRoot ('builds\'+$BuildName)
$manifest=Get-Content -LiteralPath (Join-Path $inputRoot 'BUILD_MANIFEST.json') -Raw | ConvertFrom-Json
if($manifest.nativeCandidateExecuted -or $manifest.testMode -ne 'memory-only' -or @($manifest.tests | Where-Object {$_.summary -notmatch 'failures=0'}).Count){throw 'A complete passing guarded build is required'}
foreach($entry in $manifest.inputs){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $entry.path) -Algorithm SHA256).Hash -ne $entry.sha256){throw ('Build input changed: '+$entry.path)}}
foreach($entry in $manifest.outputs){if((Get-FileHash -LiteralPath (Join-Path $inputRoot $entry.path) -Algorithm SHA256).Hash -ne $entry.sha256){throw ('Build output changed: '+$entry.path)}}
$compiler=Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'
if(-not (Test-Path -LiteralPath $compiler)){$found=Get-Command makensis.exe -ErrorAction SilentlyContinue;if($null -eq $found){throw 'NSIS 3 Unicode is required; no tools are installed automatically'};$compiler=$found.Source}
$outputRoot=Join-Path $taskRoot 'publication\artifacts'
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
$output=Join-Path $outputRoot $OutputName
if(Test-Path -LiteralPath $output){throw 'Choose a fresh output filename'}
$recipeFiles=@('installer/SlicerCleaner.nsi','installer/TESTING.txt','LICENSE.txt','THIRD-PARTY-NOTICES.txt','licenses/NSIS.txt','source/SlicerCleaner.ico','build_installer.ps1')
$recipeHashes=@{};foreach($relative in $recipeFiles){$recipeHashes[$relative]=(Get-FileHash -LiteralPath (Join-Path $taskRoot $relative) -Algorithm SHA256).Hash}
$log=& $compiler /NOCONFIG /WX /V4 ('/DSOURCE_ROOT='+$taskRoot) ('/DAPP_FILES='+$inputRoot) ('/DOUTPUT_FILE='+$output) (Join-Path $taskRoot 'installer\SlicerCleaner.nsi') 2>&1
$code=$LASTEXITCODE
$log | Set-Content -LiteralPath (Join-Path $outputRoot ($OutputName+'.build.log')) -Encoding utf8
if($code -ne 0){$log | Write-Output;throw 'Installer compilation failed'}
foreach($relative in $recipeFiles){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $relative) -Algorithm SHA256).Hash -ne $recipeHashes[$relative]){throw 'Installer recipe changed during compilation'}}
foreach($entry in $manifest.outputs){if((Get-FileHash -LiteralPath (Join-Path $inputRoot $entry.path) -Algorithm SHA256).Hash -ne $entry.sha256){throw 'Application output changed during installer compilation'}}
$sha=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
$report=@{installer=$OutputName;sha256=$sha;bytes=(Get-Item -LiteralPath $output).Length;sourceBuild=('builds/'+$BuildName);sourceBuildManifestSha256=(Get-FileHash -LiteralPath (Join-Path $inputRoot 'BUILD_MANIFEST.json') -Algorithm SHA256).Hash;recipeSha256=$recipeHashes;nativeCleanerExecuted=$false;installerExecuted=$false;nativeAcceptance='pending';compilerVersion=(& $compiler /VERSION);compilerSha256=(Get-FileHash -LiteralPath $compiler -Algorithm SHA256).Hash;payload=@()}
foreach($name in @('SlicerCleaner.exe','SlicerCleaner.exe.config','SlicerCleaner-Simulator.exe','SlicerCleaner-Simulator.exe.config')){$report.payload+=@{name=$name;sha256=(Get-FileHash -LiteralPath (Join-Path $inputRoot $name) -Algorithm SHA256).Hash}}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $outputRoot ($OutputName+'.json')) -Encoding utf8
Write-Output ('INSTALLER_COMPILED_ONLY '+$output)
Write-Output ('SHA256 '+$sha)
