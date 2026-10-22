# PS2Recomp patch set

`ps2recomp-upstream-prs.patch` = open upstream PS2Recomp pull requests merged on top of the pinned
commit `eb8688b2fd191129f103a39543002c005b33409c`. Applied automatically by `tools/windows/build.bat`
and `tools/build_runner.sh` (only when the patch file changes).

| PR | Author | What it fixes for SFEXA |
|---|---|---|
| [#354](https://github.com/ran-j/PS2Recomp/pull/354) | lfsayrn | `sceCdCallback` — libcdvd completion callback (CRI DVCI waits on it; blocker 7) |
| [#355](https://github.com/ran-j/PS2Recomp/pull/355) | lfsayrn | Load IRX module buffers from IOP RAM (blocker 4; our override did the same) |
| [#304](https://github.com/ran-j/PS2Recomp/pull/304) | Peter J De Sousa | Decode a delay slot that lies past the function's end (recompiler side of blocker 3) |
| [#338](https://github.com/ran-j/PS2Recomp/pull/338) | abilliontokens | Run IOP RPC servers on their sceSifRpcLoop thread under the IOP scheduler |
| [#339](https://github.com/ran-j/PS2Recomp/pull/339) | abilliontokens | Deliver EE sceSifSendCmd to the IOP, implement SIF_CMD_SET_SREG |
| [#346](https://github.com/ran-j/PS2Recomp/pull/346) | abilliontokens | Block AllocateFpl on an empty pool until FreeFpl/DeleteFpl |

Not included yet (conflict with the set above, revisit): #359 (vfprintf into newlib string FILEs —
fixes the `vfprintf error: Invalid file handle` spam), #356, #342, #266, #289.

## Regenerating
```
cd PS2Recomp
git fetch origin '+refs/pull/*/head:refs/remotes/pr/*'
git checkout -B sfexa eb8688b
git merge --no-edit pr/354 pr/355 pr/304 pr/338 pr/339 pr/346   # one by one
git diff --binary eb8688b sfexa > ../Project-GeoFortress/patches/ps2recomp-upstream-prs.patch
```
When these PRs land upstream, bump the pinned commit and drop them from the set.
