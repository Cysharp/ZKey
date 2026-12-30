# Builds native/<abi>/libzenzinfer.so from the external/ZenzInfer submodule.
#
#   pwsh src/ZKey/native/build-zenzinfer.ps1 -Zig C:/tools/zig-0.17.1/zig.exe
#
# Needs Zig 0.17.1 and an Android NDK (ANDROID_NDK_HOME, or -Ndk). The libraries are committed,
# so this is only run after the submodule moves to another commit; PROVENANCE.md says which
# commit and which tools the committed ones were built with.
param(
    [string]$Zig = 'zig',
    [string]$Ndk = $env:ANDROID_NDK_HOME
)

$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$source = Join-Path $root 'external/ZenzInfer'
if (-not (Test-Path (Join-Path $source 'build.zig'))) { throw 'external/ZenzInfer is empty. Run: git submodule update --init' }
if (-not $Ndk -or -not (Test-Path $Ndk)) { throw 'No Android NDK: set ANDROID_NDK_HOME or pass -Ndk.' }

$hostTag = if ($IsWindows) { 'windows-x86_64' } elseif ($IsMacOS) { 'darwin-x86_64' } else { 'linux-x86_64' }
$exe = if ($IsWindows) { '.exe' } else { '' }
$toolchain = (Join-Path $Ndk "toolchains/llvm/prebuilt/$hostTag").Replace('\', '/')
$sysroot = "$toolchain/sysroot"
$work = (Join-Path $root 'artifacts/zenzinfer').Replace('\', '/')
New-Item -ItemType Directory -Force $work | Out-Null

# The oldest Android the library is linked for. ZKey itself needs a newer one.
$api = 24

$targets = @(
    # ARMv8.2 with the dot product extension: every phone core since about 2018. The kernels
    # of the engine are several times slower without it.
    @{ Abi = 'arm64-v8a'; Triple = 'aarch64-linux-android'; Cpu = 'generic+dotprod+fullfp16+lse' }
    # The baseline, only there for the emulator.
    @{ Abi = 'x86_64'; Triple = 'x86_64-linux-android'; Cpu = '' }
)

foreach ($target in $targets) {
    $triple = $target.Triple
    $out = "$work/$($target.Abi)"

    # Zig is told where bionic is with a libc file.
    $libc = "$work/libc-$($target.Abi).txt"
    @(
        "include_dir=$sysroot/usr/include"
        "sys_include_dir=$sysroot/usr/include/$triple"
        "cc_dir=$sysroot/usr/lib/$triple/$api"
        "crt_dir=$sysroot/usr/lib/$triple/$api"
        'msvc_lib_dir='
        'kernel32_lib_dir='
        'darwin_sdk_dir='
    ) | Set-Content -Path $libc -Encoding ascii

    $arguments = @('build', '-Doptimize=ReleaseFast', "-Dtarget=$triple.$api", '--libc', $libc, '--cache-dir', "$work/cache", '-p', $out)
    if ($target.Cpu) { $arguments += "-Dcpu=$($target.Cpu)" }
    Push-Location $source
    try { & $Zig @arguments } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "zig build failed for $triple" }

    $library = "$out/lib/libzenzinfer.so"
    if ($target.Abi -eq 'x86_64') {
        # Zig links x86_64 for 4 KB pages, and an emulator image with 16 KB pages refuses such a
        # library. The NDK's linker makes the shared library again from the static one.
        $library = "$out/libzenzinfer-16k.so"
        & "$toolchain/bin/clang$exe" "--target=$triple$api" -shared `
            '-Wl,--whole-archive' "$out/lib/libzenzinfer.a" '-Wl,--no-whole-archive' `
            '-Wl,-z,max-page-size=16384' '-Wl,-z,defs' '-Wl,-soname,libzenzinfer.so' -lm -ldl -o $library
        if ($LASTEXITCODE -ne 0) { throw "linking failed for $triple" }
    }

    $destination = Join-Path $PSScriptRoot "$($target.Abi)/libzenzinfer.so"
    & "$toolchain/bin/llvm-strip$exe" --strip-unneeded -o $destination $library
    if ($LASTEXITCODE -ne 0) { throw "llvm-strip failed for $triple" }
    '{0}  {1}  {2:N0} bytes' -f (Get-FileHash $destination -Algorithm SHA256).Hash.ToLowerInvariant(), "$($target.Abi)/libzenzinfer.so", (Get-Item $destination).Length
}
