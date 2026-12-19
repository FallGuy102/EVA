[CmdletBinding()]
param(
    [string]$SkillRoot = (Join-Path $env:USERPROFILE '.codex\skills\motion-showreel'),
    [switch]$VerifyOnly,
    [switch]$ReusePicture,
    [switch]$Preview
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
function Invoke-FilmStep {
    param([string]$Program,[string[]]$Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program failed ($LASTEXITCODE)" }
}
try {
    foreach ($folder in 'audio','out','qa') { [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot $folder)) }
    $renderer = Join-Path $SkillRoot 'scripts\render.mjs'
    $inspector = Join-Path $SkillRoot 'scripts\inspect.mjs'
    $editor = Join-Path $SkillRoot 'scripts\editor.mjs'
    if ($Preview) {
        Invoke-FilmStep node @($editor,'.','--size','3840x2160','--fps','30')
        return
    }
    if (!$VerifyOnly) {
        Invoke-FilmStep node @('score.mjs')
        Invoke-FilmStep ffmpeg @('-v','error','-y','-i','audio/master.wav','-af','volume=3.65dB','-ar','48000','-ac','2','-c:a','pcm_s24le','audio/music.wav')
        if (!$ReusePicture) {
            Invoke-FilmStep node @($renderer,'.','--size','3840x2160','--fps','30','--workers','4','--crf','15','--out','qa/revised.mp4')
        }
        Invoke-FilmStep ffmpeg @('-v','error','-y','-i','qa/revised.mp4','-i','audio/music.wav','-map','0:v:0','-map','1:a:0','-map_metadata','-1','-map_chapters','-1','-c:v','copy','-c:a','aac','-b:a','320k','-movflags','+faststart','-metadata','title=EVA · Windows 本地语音助手','out/final.mp4')
        Invoke-FilmStep node @($renderer,'.','--size','3840x2160','--poster','4.7','--out','out/poster.png')
        Invoke-FilmStep node @($renderer,'.','--size','1920x1080','--determinism')
        Invoke-FilmStep node @($renderer,'.','--size','1920x1080','--text-check','--out','qa/text')
    }
    Invoke-FilmStep node @($inspector,'qa','out/final.mp4','--out','qa/final','--expect-size','3840x2160','--expect-fps','30','--expect-duration','72','--audio','required')
} finally { Pop-Location }
