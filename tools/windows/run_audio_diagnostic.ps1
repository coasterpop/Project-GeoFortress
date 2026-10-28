# GPT6: manual gameplay only; preserve cards and the accepted progressive renderer.
# Legacy SPU statistics stop at 200 key-ons; voices.tsv is the extended trace.
# Install with install_audio_trace.py and build the runner before using it.
# PCM capture is continuous until exit.
$ErrorActionPreference = 'Stop'
$env:PS2X_VOICE_BANK_RETRY = '0'
$tag = 'audio_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '_gpt6'
& "$PSScriptRoot/check_blockers_local.ps1" -AudioTrace -Unmuted -KeepCards -Tag $tag
