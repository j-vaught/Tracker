param([switch]$NoRestore)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project=Join-Path $repo 'src\Tracker\Tracker.csproj'
$output=Join-Path $repo 'dist\win-x64'
$arguments=@('publish',$project,'-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:DebugType=None','-o',$output)
if($NoRestore){$arguments+='--no-restore'}else{$arguments+=@('--configfile',(Join-Path $repo 'src\NuGet.Config'))}
& dotnet @arguments
if($LASTEXITCODE -ne 0){throw "Publish failed ($LASTEXITCODE)"}
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $output 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $repo 'NOTICE') -Destination (Join-Path $output 'NOTICE.txt')
Copy-Item -LiteralPath (Join-Path $repo 'src\Tracker\Portable-README.txt') -Destination (Join-Path $output 'README.txt')
$noticeReadme=[IO.File]::ReadAllText((Join-Path $repo 'README.md'))
$noticeStart=$noticeReadme.IndexOf('## Third-party notices',[StringComparison]::Ordinal)
if($noticeStart -lt 0){throw 'README third-party notices section is missing.'}
[IO.File]::WriteAllText((Join-Path $output 'THIRD_PARTY_NOTICES.md'),$noticeReadme.Substring($noticeStart).Replace('src/Tracker/licenses/','licenses/'))
$assets=Get-Content (Join-Path $repo 'src\Tracker\obj\project.assets.json') -Raw | ConvertFrom-Json
$framework=$assets.project.frameworks.PSObject.Properties | Select-Object -First 1 -ExpandProperty Value
foreach($dependency in $framework.downloadDependencies | Where-Object {$_.name -in @('Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64')}){
 $version=($dependency.version.Trim('[',']').Split(',')[0]).Trim()
 foreach($cache in $assets.packageFolders.PSObject.Properties.Name){
  $package=Join-Path $cache ($dependency.name.ToLowerInvariant()+'\'+$version)
  foreach($notice in @('LICENSE','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')){if(Test-Path -LiteralPath (Join-Path $package $notice)){Copy-Item -LiteralPath (Join-Path $package $notice) -Destination (Join-Path $output ('licenses\'+$dependency.name+'-'+$notice))}}
 }
}
Write-Output "Portable build: $output\Tracker.exe"
