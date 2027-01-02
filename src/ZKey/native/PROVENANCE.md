# Mozc binaries

Both files come from the official `google/mozc` GitHub Actions runs for commit
`83e3c2bc7dd937cdfaeefc12dffce68a1e4a58bb` (2026-12-25). Nothing was built locally.

| File | Source |
|---|---|
| `native/<abi>/libmozc.so` | "CI for Android" run 51824267709, artifact `native_libs.zip`, then `llvm-strip --strip-unneeded` (15 MB → 5.3 MB per ABI) |
| `Assets/mozc.data` | "CI for Linux" run 51824267802, artifact `mozc.zip`: the OSS data set embedded in `usr/lib/mozc/mozc_server`, carved out by its magic number and footer length, SHA-1 footer verified |

The engine and the data set must come from the same commit.

`mozc.data` is the output of the Bazel target `//data_manager/oss:mozc_dataset_for_oss`.
Carving it from the Linux binary is a stopgap for the spike; a reproducible build
(Linux or macOS host, see `docs/build_mozc_for_android.md` in the Mozc repository) should
produce both files once the dictionary needs to be customized.

Mozc is BSD 3-Clause licensed; its data set bundles third-party dictionaries with their own
notices (see `data/installer/credits_en.html` in the Mozc repository).

# ZenzInfer binaries

ZenzInfer (`github.com/nuskey8/ZenzInfer`, MIT License) is the submodule `external/ZenzInfer`.
The commit the submodule points at is the one everything below comes from: now
`95fc34043b20ff5dd156ff418b48977df77b4f29` (2026-12-29; the 0.2.0 tag that followed changes
version numbers only).

| What | Where it comes from |
|---|---|
| The C# binding | Compiled from `external/ZenzInfer/bindings/csharp/ZenzInfer/*.cs` as it is (see `ZKey.csproj`); there is no copy |
| `native/<abi>/libzenzinfer.so` | Built by `native/build-zenzinfer.ps1` and committed |

The committed libraries were built on Windows with Zig 0.17.1 (official build, SHA-256
checked) and the bionic libc of NDK 29.0.14206865. Run with the same two tools, the script
makes the same files byte for byte (checked 2026-12-30), so after a run `git status` says
whether anything changed. What the script does:

```
zig build -Doptimize=ReleaseFast -Dtarget=aarch64-linux-android.24 -Dcpu=generic+dotprod+fullfp16+lse --libc <libc file>
zig build -Doptimize=ReleaseFast -Dtarget=x86_64-linux-android.24 --libc <libc file>
```

then, for x86_64 only, the NDK's clang links the shared library again from the static one
with `-z max-page-size=16384` (an emulator image with 16 KB pages refuses the 4 KB one Zig
makes), then `llvm-strip --strip-unneeded`. The libc file names the NDK sysroot.

The CPU features are chosen at build time: the arm64 library needs ARMv8.2 with the dot
product extension (every phone core since about 2018); the x86_64 one is the slow baseline
and only there for the emulator.

To move to a newer ZenzInfer: check out the commit in `external/ZenzInfer`, run the script,
commit the submodule and the two libraries together, and make `Assets/licenses/zenzinfer.txt`
again if its `LICENSE` changed.

The zenz models (GGUF, CC BY-SA 4.0, by Miwa-Keita on Hugging Face) are not in the
repository or the APK: the app's screen copies the file the user picks into the app's private
files folder, and the engine and the benchmark read it from there.

# English word list

`Assets/words-en.txt`, the words offered while typing in English mode, is made from the
English word list of the AOSP keyboard (LatinIME, Apache License 2.0):

```
https://android.googlesource.com/platform/packages/inputmethods/LatinIME/+/refs/heads/main/dictionaries/en_wordlist.combined.gz
```

as it was on 2027-01-02: the list's own header says `version=54`, and the file's SHA-256 is
`07682388185c285d307e341d1733331af8699f735b4137e9f22571017fab69d2`. `tools/make-words-en.py`
makes the asset from the unpacked file and says what it keeps: the words written in letters
with a frequency of 60 or more, 60,439 of the list's 165,544, without the ones marked as
offensive or as no word. Run on the same file it makes the same asset byte for byte.

# License notices in the app

`Assets/licenses/*.txt` are what the licenses screen (`LicensesActivity`) shows:

| File | Source |
|---|---|
| `mozc.txt` | `src/data/installer/credits_en.html` of the Mozc commit above, tags removed |
| `zenzinfer.txt` | `LICENSE` of the ZenzInfer commit above |
| `zig.txt` | `LICENSE` of the Zig 0.17.1 distribution (its standard library is linked into `libzenzinfer.so`) |
| `dotnet-runtime.txt` | `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT` of the NuGet package `Microsoft.NETCore.App.Runtime.NativeAOT.android-arm64` 11.0.0 |
| `dotnet-android.txt` | the same two files of the pack `Microsoft.Android.Runtime.NativeAOT.37.android-arm64` 37.2.29 |
| `zenz-model.txt` | written here; the license is the one the model's Hugging Face page states |
| `aosp-latinime.txt` | `NOTICE` of LatinIME (branch `main`, 2027-01-02) as it is, under a few lines written here that say what was taken and changed |

Lines longer than 80 letters are wrapped; nothing else is changed. They are to be made again
when one of those versions changes.
