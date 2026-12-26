# HNS Plus licensing and source audit

Audit of the published HNS Plus 208.1, WiiCompiled setup build 3 and HNS Plus Launcher 1.2.13 and 1.2.14 releases. This audit records technical evidence and remaining licensing questions. It is not a legal certification.

## Verified mod source

The supplemental HNS-Plus-Source-208.1.zip contains the preferred source and build scripts for the mod code in the original releases. No game dump, course archives, NAND, saved games, credentials or signing keys are included.

Independent source rebuilds produced byte-identical PAL, NTSC-U, NTSC-J and Korean HNS binaries, the loader, the complete WiiCompiled Code.pul and the WiiLink payload. See verified-code.json for SHA-256 values. callbacks.txt matches after CRLF normalization.

The PAL mod and loader use the original hns-208.1 source tag, commit 417f1cc8e74fcc2512a6e8529731bec04e9238f8. The non-PAL binaries use the same source with HNS_PRIVATE_WFC=1 and HNS_CUPS unset. This verifies source correspondence, not functional support for those regions. WiiCompiled's native source has four deliberate differences in link addresses and item-hit handling. That exact source is included separately.

## License obligations

Original HideNSeek code and modifications to its files remain available under MPL 2.0. Preserve the upstream LICENSE and copyright notices. Hybrid drift is derived from Retro Rewind GPLv3 code credited to Ismy, CLF78 and Ro. The combined mod containing Hybrid drift is also made available under GPLv3 as a larger work under MPL section 3.3. This does not erase the MPL rights in the original covered files. New files containing GPL code remain GPL. The GPL text is included as COPYING-GPL-3.0.txt. No separately applied MPL Exhibit B restriction was found in the covered source. The standard Exhibit B template at the end of MPL is not itself a restriction applied to every file.

Pulsar portions retain their MIT license and MelgMKW attribution. WiiLink portions retain the altered-source notice and PRIVATE-WFC-LICENSE. Online communications credit to WiiLink WFC - https://wfc.wiilink.ca. BOZO WFC is the independent HNS Plus service name. It does not imply endorsement by WiiLink, CLF78 or Retro Rewind.

The Windows runtime and translator are GPLv3, with their bundled dependencies retaining their own terms. Their exact source as distributed in setup build 3 is included in the supplemental archive. The independently built Windows game executable is produced on the user's PC from the user's own game dump. It is not a published release asset. Local model-guard build 4 is outside this audit and remains unpublished.

## Launcher correspondence

Both published launcher EXEs are byte-identical to their retained publish outputs. All 908 tracked files in the 1.2.14 source ZIP match the hns-1.2.14 Git tag after CRLF normalization. All application source in 1.2.13 matches its tag. Its release workflow file differs. The versioned source ZIP is the authoritative build snapshot for that version. A fresh byte-identical launcher rebuild was not established by this audit. Preserve GPLv3 and the Wheel Wizard upstream notices. Release pages link the exact matching source ZIPs and build instructions.

## Remaining issues

The mod ZIP includes 100 SZS course and UI archives. The source-code licenses do not establish redistribution permission for those assets, Nintendo content, third-party artwork or music within them. asset-rights.json records every archive and hash. Author permissions and asset-specific licenses must be collected, or affected assets must be replaced or removed in a future release. Public availability of a pack is not proof of permission. This audit does not claim that these assets are licensed under MPL or GPL.

The tool source and notice gaps recorded in the initial audit have been addressed by the [tool source remediation](TOOL-SOURCE-REMEDIATION.md). Matching source archives, distro patches, build recipes and notices are downloadable beside the binaries. A setup package with licenses and source-download links is available. Third-party binaries were verified against retained upstream distributions and NuGet packages. Independent byte-identical rebuilds of the compilers are not claimed. Proprietary Microsoft DXIL retains its separate terms. The original supplemental source archive preserves the initial audit as a historical snapshot. This follow-up supersedes that snapshot's unresolved tool-source paragraph.

Release ZIPs and version tags were not silently replaced during this audit. Supplemental source and this report are added alongside them. Existing download hashes continue to identify the originally published artifacts.
