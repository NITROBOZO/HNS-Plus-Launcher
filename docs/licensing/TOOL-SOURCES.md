# Tool source distribution

# Tool source remediation for Windows setup build 3

The missing third-party tool source distribution has been supplied in [HNS-Plus-Tool-Sources-Build3.zip](https://github.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Tool-Sources-Build3.zip). SHA-256 is f91c756ecb648ca368fc1f890993550c792b5ef341cc7a307e5607db201447fe.

It contains 16 source snapshots/packages, including full distro source, patches and recipes for the Cygwin libraries, WIT 3.05a r8638, GNU Make 4.4.1 and the pinned MinGW tools. Additional source snapshots cover CMake, Ninja, Dawn, DirectXShaderCompiler, Tomlyn and YamlDotNet. Source and build-script pointers are pinned for the permissively licensed LLVM/Python components. Applicable license texts, exception texts, copyright notices and .NET third-party notices are preserved in notices/.

All 1,709 EXE, DLL, SO and library files in the original setup have hashes and component assignments in binary-source-map.json. The compiler, CMake, Ninja, WIT/Cygwin, Dawn, ImGui/GLFW example libraries and translator external dependencies are byte-identical to retained upstream archives or NuGet packages. The four HNS translator files have source in the separate HNS source release. The Cygwin library version matches use binary version/build strings and the original WIT distribution. Its historical source packages contain both x86 and x86_64 build recipes.

The new [Windows package with notices](https://github.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Windows-ToolNotices.zip) preserves all 19,200 original setup entries, with the same entry CRCs and sizes, and adds a licenses/ directory and direct source-download records. It changes no game code. The original source-verified setup ZIP remains available for historical source correspondence. The launcher feed selects the package containing the notices for future setups. Existing installed executables are unaffected.

This resolves the source-distribution and notice omissions identified in the earlier report. It does not claim independent byte-identical rebuilds of the third-party compilers. It does not extend MPL or GPL to third-party assets. The proprietary Microsoft dxil.dll signing library remains under Microsoft's redistribution terms, supplied with the notices. It is separate from the open-source dxcompiler.dll. No corresponding open-source code is asserted for the proprietary signing component.

The generic upstream notices contained outdated dependency versions. dependency-versions.json and THIRD-PARTY-NOTICES-HNS.md record the actual shipped versions, including SDL 3.4.10, Dawn v20260807.225922, fmt 12.1.0, zlib-ng 2.3.3 and .NET 8.0.34.
