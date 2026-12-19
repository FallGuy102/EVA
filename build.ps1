param([switch]$TestBuild)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
function Invoke-DotnetStep {
    & dotnet @args
    if($LASTEXITCODE){throw 'dotnet failed'}
}
$null=New-Item -ItemType Directory -Force lib,.build,dist
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach($def in @(
    @{id='org.k2fsa.sherpa.onnx';sha='899D99B2D6DAC47490771872C9317238077FD2A931B2DF705D82620EE820687D';folder='lib/net10.0/'},
    @{id='org.k2fsa.sherpa.onnx.runtime.win-x64';sha='0BE6EC94FF038281433A58A7F88D28F44EFD33F6B2E7D72D2200E02DF3F7D40D';folder='runtimes/win-x64/native/'}
)){
    $id=$def.id
    $path=Join-Path $PWD ".build/$id.nupkg"
    if(!(Test-Path -LiteralPath $path)){
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$id/2.0.4/$id.2.0.4.nupkg" -OutFile $path
    }
    if((Get-FileHash -LiteralPath $path).Hash -ne $def.sha){throw "$id checksum mismatch"}
    $z=[IO.Compression.ZipFile]::OpenRead($path)
    try{
        foreach($file in $z.Entries){
            if($file.FullName.StartsWith($def.folder) -and $file.Name.EndsWith('.dll')){
                [IO.Compression.ZipFileExtensions]::ExtractToFile($file,(Join-Path $PWD "lib/$($file.Name)"),$true)
            }
        }
    }finally{$z.Dispose()}
}
$out=Join-Path $PWD ('.build/app-'+[guid]::NewGuid().ToString('N'))
Invoke-DotnetStep publish app/Luma.csproj -c Release -r win-x64 --self-contained '-p:DebugType=None' -o $out
Copy-Item setup/eva.txt,NOTICE.md -Destination $out
if(Test-Path notices){Copy-Item notices -Destination $out -Recurse}
$bundle=Join-Path $PWD '.build/app.zip'
if(Test-Path -LiteralPath $bundle){Remove-Item -LiteralPath $bundle}
[IO.Compression.ZipFile]::CreateFromDirectory($out,$bundle,[IO.Compression.CompressionLevel]::Fastest,$false)
if($TestBuild){
    Invoke-DotnetStep publish installer/Setup.csproj -c Release '-p:DefineConstants=SETUP_TEST' '-p:DebugType=None' -o .build/test
}else{
    Invoke-DotnetStep publish installer/Setup.csproj -c Release '-p:DebugType=None' -o dist
    (Get-FileHash dist/EVA-Setup.exe).Hash.ToLowerInvariant()+'  EVA-Setup.exe' | Set-Content dist/SHA256SUMS.txt -Encoding ascii
}
