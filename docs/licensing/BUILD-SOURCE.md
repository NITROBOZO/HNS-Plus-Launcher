# Building the source snapshots

Use Python 3 and install pyelftools. For native Code.pul capture also install unicorn. Use devkitPPC r33 (GCC 8.2.0) for HNS.

1. Place devkitPPC at mod-source/devkitPPC as expected by src/make.py. Adjust the compiler path if necessary.
2. In mod-source/src run HNS_PRIVATE_WFC=1 HNS_CUPS=1 python3 make.py for PAL and Loader.bin.
3. Run HNS_PRIVATE_WFC=1 python3 make.py without HNS_CUPS for E/J/K. Preserve the PAL output separately because make.py recreates its bin directory.
4. native-source/src contains the different fixed-address source used by WiiCompiled. The matching make.py is supplied. Place the compiler at native-source/devkitPPC and compile with HNS_PRIVATE_WFC=1 HNS_CUPS=1. capture-native.py uses its ELF symbols and emulates installer writes to generate Code.pul and callbacks.txt in rebuilt-native/.
5. The WiiLink source snapshot is wfc-source/. Use devkitPPC from the Windows setup compiler installation supporting C++20. Set DEVKITPPC, enter wfc-source/payload and run python make-payload.py -gRMCPD00 '-DWWFC_DOMAIN="5c04a5cb.nip.io"'. To reproduce the existing payload exactly, set wwfcPayload.cpp modification time to local Thu Dec 24 13:30:04 2026 before compilation. Its __TIMESTAMP__ macro embeds that source-file timestamp. The code is otherwise identical to the independently rebuilt payload.
6. windows-source/ contains the runtime, translator, aurora, dependency sources, project configuration and setup scripts from the published Windows build 3 ZIP. Follow Install.ps1 with a legally supplied PAL RMCP01 game. Portable compiler binaries and third-party libraries are in the original Windows ZIP. The built HNS-Plus.exe uses game-derived translations created on your PC. Do not redistribute the game-derived translations or dump as part of this source release.

The existing source/HideNSeek/LICENSE and source/wfc-patcher-wii/LICENSE retain the original upstream license notices. COPYING-GPL-3.0.txt also covers the combined mod with the GPL Hybrid drift contribution. See LICENSE-AUDIT.md for source verification limits and unresolved asset rights.
