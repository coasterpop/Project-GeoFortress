param([switch]$VifProfile, [switch]$WaitProfile)
# GPT6: experimental real side-raster mode; owner cards, manual game controls.
$ErrorActionPreference='Stop'
# GPT6: avoid DetailedStats here: its periodic VRAM scan perturbs frame timing.
& (Join-Path $PSScriptRoot 'check_blockers_local.ps1') -SideExpansion -KeepCards -Tag side_expansion_gpt6 -VifProfile:$VifProfile -Profile:$WaitProfile -VifHostProfile owncallers
