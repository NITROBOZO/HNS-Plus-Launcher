# Build tool source locations

These identify upstream sources. Verification of every shipped binary against these sources remains outstanding.

- WiiCompiled runtime and translator https://github.com/patchzyy/Wiicompiled . Exact HNS setup build 3 sources are in windows-source/ in this archive.
- LLVM-MinGW 20260616, LLVM 22.1.8 https://github.com/mstorsjo/llvm-mingw/releases/tag/20260616 . Includes build scripts and pointers to LLVM and mingw-w64 revisions.
- Ninja 1.13.2 https://github.com/ninja-build/ninja/tree/v1.13.2 . Apache 2.0.
- CMake 4.3.3 https://cmake.org/download/ . BSD-style license and bundled dependencies.
- Wiimms ISO Tools 3.05a r8638 https://wit.wiimm.de/download.html and https://wit.wiimm.de/info/gpl.html . GPL source and bundled Cygwin libraries require separate source coverage.
- Cygwin https://cygwin.com/ . Preserve each component's applicable license and corresponding source.
- devkitPPC r33 is the compiler used for the verified HNS source builds. Compiler is obtained separately, not included in this supplemental source archive. https://github.com/devkitPro/buildscripts

The Windows ZIP already includes sources and license files for many runtime dependencies under Launcher/artifacts/dependencies and aurora-main. Do not remove their notices when repackaging.
