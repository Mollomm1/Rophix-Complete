# rophix bootstrappers: modern rewrite of the 2016 installer\ (Bootstrapper, BootstrapperClient, BootstrapperQTStudio,
# BootstrapperRccService). C++20, Win32 + WinHTTP + CNG, zlib 1.3.1/minizip vendored, no boost, ATL or MFC.
#   cmake -S . -B build -A x64 && cmake --build build --config Release   ->  build\Release\*.exe
cmake_minimum_required(VERSION 3.20)
project(RophixBootstrapper LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>") # static CRT: one exe, nothing to install first
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY_RELEASE ${CMAKE_BINARY_DIR}/Release)

add_library(zlib STATIC
	third_party/zlib/adler32.c third_party/zlib/compress.c third_party/zlib/crc32.c third_party/zlib/deflate.c
	third_party/zlib/infback.c third_party/zlib/inffast.c third_party/zlib/inflate.c third_party/zlib/inftrees.c
	third_party/zlib/trees.c third_party/zlib/uncompr.c third_party/zlib/zutil.c
	third_party/minizip/unzip.c third_party/minizip/ioapi.c third_party/minizip/iowin32.c)
target_include_directories(zlib PUBLIC third_party/zlib third_party/minizip)
target_compile_definitions(zlib PRIVATE _CRT_SECURE_NO_WARNINGS NOCRYPT NOUNCRYPT)
target_compile_options(zlib PRIVATE /W0)

add_library(bootcore STATIC
	src/common/Util.cpp src/common/Http.cpp src/common/Zip.cpp src/common/Dialog.cpp
	src/common/Shell.cpp src/common/Bootstrapper.cpp src/common/Patcher.cpp src/common/Signature.cpp src/common/Anticheat.cpp)
target_link_libraries(bootcore PUBLIC zlib winhttp comctl32 shell32 ole32 bcrypt ntdll winmm wintrust crypt32)
# -DROPHIX_SIGNER=<code signing cert sha1>: downloads must be authenticode signed by it
set(ROPHIX_SIGNER "" CACHE STRING "sha1 thumbprint of the cert that signs the bootstrapper + client")
if(ROPHIX_SIGNER)
	target_compile_definitions(bootcore PRIVATE ROPHIX_SIGNER="${ROPHIX_SIGNER}")
endif()
# -DROPHIX_AC_SECRET=<same as games Anticheat:LauncherSecret>: signs the player launcher's anticheat heartbeats
set(ROPHIX_AC_SECRET "" CACHE STRING "launcher anticheat heartbeat secret (games appsettings Anticheat:LauncherSecret)")
if(ROPHIX_AC_SECRET)
	target_compile_definitions(bootcore PRIVATE ROPHIX_AC_SECRET="${ROPHIX_AC_SECRET}")
endif()
# -DROPHIX_CHANNEL=<name>: a build for a second stack (deploy\instance.py bootstrapper passes the instance, e.g. staging):
# installs next to prod's (own folder, registry, rophix-player-<name>: protocol, "Rophix Player - <name>"), no anticheat
set(ROPHIX_CHANNEL "" CACHE STRING "release channel (empty: prod)")
if(ROPHIX_CHANNEL)
	target_compile_definitions(bootcore PUBLIC ROPHIX_CHANNEL="${ROPHIX_CHANNEL}")
endif()
target_compile_definitions(bootcore PUBLIC UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX _WIN32_WINNT=0x0A00)
target_compile_options(bootcore PUBLIC /W4 /utf-8 /permissive- /EHsc /wd4100)

function(bootstrapper name dir)
	add_executable(${name} WIN32 src/${dir}/main.cpp src/${dir}/${dir}.rc res/app.manifest)
	target_link_libraries(${name} PRIVATE bootcore)
	target_link_options(${name} PRIVATE /MANIFEST:EMBED)
endfunction()

bootstrapper(RophixPlayerLauncher player)
bootstrapper(RophixStudioLauncherBeta studio)
bootstrapper(RophixRCCServiceBootstrapper rcc)
