# GPT6: native EXA baseline. Existing cards; no HUD/projection/progressive overrides.
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'check_blockers_local.ps1') -Original43 -Progressive:$false -KeepCards -Tag original_43_gpt6
