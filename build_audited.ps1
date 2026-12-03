param([string]$BuildName=('audited-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($BuildName -notmatch '^[a-zA-Z0-9_-]+$'){throw 'Invalid build name'}
$taskRoot=$PSScriptRoot
$buildRoot=Join-Path $taskRoot ('builds\'+$BuildName)
if(Test-Path -LiteralPath $buildRoot){throw 'A fresh output directory is required. No staging files are deleted.'}
New-Item -ItemType Directory -Path $buildRoot | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'source') -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
$tests=@('TestRunner.cs','ExpansionTests.cs','AutomaticTests.cs','ManagedTests.cs','ModelArchiveTests.cs','DeferredTests.cs','AuditRegressionTests.cs','HardeningTests.cs','PresetArchiveTests.cs') | ForEach-Object {Join-Path $taskRoot ('tests\'+$_)}
$catalog=Join-Path $taskRoot 'data\slicer-catalog.json'
$bundledModels=Join-Path $taskRoot 'data\bundled-models.tsv'
$icon=Join-Path $taskRoot 'source\SlicerCleaner.ico'
$proof=Join-Path $taskRoot 'tests\GuidedRenderProof.cs'
$smoke=Join-Path $taskRoot 'tests\GuiSmoke.cs'
$inputs=@($sources)+@($tests)+@($catalog,$bundledModels,$icon,$proof,$smoke,(Join-Path $taskRoot 'source\app.manifest'),(Join-Path $taskRoot 'source\simulator.manifest'),(Join-Path $taskRoot 'source\SlicerCleaner.exe.config'),(Join-Path $taskRoot 'build.ps1'),(Join-Path $taskRoot 'build_audited.ps1'))
$before=@{};foreach($path in $inputs){$before[$path]=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}
$versionMatch=[regex]::Match([IO.File]::ReadAllText((Join-Path $taskRoot 'source\BuildInfo.cs')),'AssemblyVersion\("([0-9.]+)"\)')
if(-not $versionMatch.Success){throw 'Assembly version missing'}
foreach($name in @('app.manifest','simulator.manifest')){
 $identity=[xml][IO.File]::ReadAllText((Join-Path $taskRoot ('source\'+$name)))
 if([string]$identity.assembly.assemblyIdentity.version -ne $versionMatch.Groups[1].Value){throw 'Manifest and assembly versions differ'}
}
$common=@('/nologo','/codepage:65001','/warn:4','/warnaserror+','/optimize+','/platform:anycpu','/langversion:5','/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.Security.dll','/r:System.Management.dll','/r:System.Xml.dll','/r:Microsoft.CSharp.dll',('/resource:'+$catalog+',SlicerCleaner.Catalog.json'),('/resource:'+$bundledModels+',SlicerCleaner.BundledModels.tsv'),('/resource:'+$icon+',SlicerCleaner.AppIcon.ico'),('/win32icon:'+$icon))

& $compiler @common '/target:winexe' ('/win32manifest:'+(Join-Path $taskRoot 'source\app.manifest')) ('/out:'+(Join-Path $buildRoot 'SlicerCleaner.exe')) @sources
if($LASTEXITCODE -ne 0){throw 'Native candidate compilation failed'}
& $compiler @common '/target:winexe' '/define:TESTER_BUILD' ('/win32manifest:'+(Join-Path $taskRoot 'source\simulator.manifest')) ('/out:'+(Join-Path $buildRoot 'SlicerCleaner-Simulator.exe')) @sources
if($LASTEXITCODE -ne 0){throw 'Simulator compilation failed'}
$config=Join-Path $taskRoot 'source\SlicerCleaner.exe.config'
foreach($name in @('SlicerCleaner.exe','SlicerCleaner-Simulator.exe')){Copy-Item -LiteralPath $config -Destination (Join-Path $buildRoot ($name+'.config'))}
$native=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $buildRoot 'SlicerCleaner.exe')))
$simulator=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $buildRoot 'SlicerCleaner-Simulator.exe')))
if($native -notmatch 'requestedExecutionLevel level="requireAdministrator"' -or $simulator -notmatch 'requestedExecutionLevel level="asInvoker"'){throw 'Manifest mismatch'}
$testSources=@($sources | Where-Object {[IO.Path]::GetFileName($_) -ne 'Program.cs'})
$results=@()
foreach($symbol in @('ISOLATED_TESTS','TESTER_BUILD')){
 foreach($suite in @('memory','gui')){
  $entry=if($suite -eq 'memory'){'TestRunner'}else{'GuiSmoke'}
  if($suite -eq 'memory'){$extra=@($tests)}else{$extra=@($smoke)}
  $exe=Join-Path $buildRoot ($suite+'-'+$symbol+'.exe')
  & $compiler @common '/target:exe' ('/define:'+$symbol) ('/main:'+$entry) ('/out:'+$exe) @testSources @extra
  if($LASTEXITCODE -ne 0){throw 'Guarded harness compilation failed'}
  Copy-Item -LiteralPath $config -Destination ($exe+'.config')


  $lines=& $exe 2>&1
  $code=$LASTEXITCODE
  $lines | Set-Content -LiteralPath (Join-Path $buildRoot ($suite+'-'+$symbol+'.txt')) -Encoding UTF8
  $lines | Where-Object {$_ -match '^FAIL|^RESULT|^GUI_SMOKE_RESULT|^   '} | Write-Output
  if($code -ne 0 -or ($lines -join ' ') -match 'Unhandled|UI_ASYNC_FAILURE'){throw 'Guarded RAM-only test failed'}
  $results+=@{suite=$suite;symbol=$symbol;summary=($lines | Where-Object {$_ -match '^RESULT|^GUI_SMOKE_RESULT'})}
 }
}
$proofExe=Join-Path $buildRoot 'GuidedProof-ISOLATED_TESTS.exe'
& $compiler @common '/target:exe' '/define:ISOLATED_TESTS' '/main:GuidedProof' ('/out:'+$proofExe) @testSources $proof
if($LASTEXITCODE -ne 0){throw 'Hidden renderer compilation failed'}
Copy-Item -LiteralPath $config -Destination ($proofExe+'.config')
$proofLines=& $proofExe 2>&1
$code=$LASTEXITCODE
$proofLines | Set-Content -LiteralPath (Join-Path $buildRoot 'ui-proof.txt') -Encoding UTF8
if($code -ne 0 -or ($proofLines -join ' ') -notmatch 'UI_PROOF_OK'){throw 'Hidden UI proof failed'}
$proofLines | Write-Output
foreach($path in $inputs){if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $before[$path]){throw ('Build input changed: '+$path)}}
$manifest=[ordered]@{version='2.6.2-rc3';nativeCandidateExecuted=$false;testMode='memory-only';generatedUtc=[DateTime]::UtcNow.ToString('o');tests=$results;inputs=@();outputs=@()}
foreach($path in $inputs){$manifest.inputs+=@{path=$path.Substring($taskRoot.Length+1).Replace('\','/');sha256=$before[$path]}}
foreach($file in Get-ChildItem -LiteralPath $buildRoot -File -Recurse){$manifest.outputs+=@{path=$file.FullName.Substring($buildRoot.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}}
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $buildRoot 'BUILD_MANIFEST.json') -Encoding UTF8
Write-Output ('BUILD_OK '+$buildRoot)
