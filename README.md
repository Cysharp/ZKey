# ZKey

[![CI](https://github.com/Cysharp/ZKey/workflows/build/badge.svg)](https://github.com/Cysharp/ZKey/actions)
[![Releases](https://img.shields.io/github/release/Cysharp/ZKey.svg)](https://github.com/Cysharp/ZKey/releases)

English | [Japanese](README.ja.md)

A Japanese keyboard (IME) for Android that types on QWERTY only: no flick input, no 12-key
layout. Written in C# on .NET 11 and compiled with Native AOT. A Bluetooth keyboard is fully
supported too: the candidates then come up in a list next to the cursor, as they do on a PC.

Conversion is done by [Mozc](https://github.com/google/mozc). With the optional
[zenz](https://huggingface.co/Miwa-Keita/zenz-v3.5-xsmall-gguf) model, run on the device by
[ZenzInfer](https://github.com/nuskey8/ZenzInfer), it also converts while you type, corrects
slips of the finger and reorders the candidates. The app asks for no permission at all, so
nothing that is typed can leave the device.

![](./docs/keyboard1.png)
![](./docs/keyboard2.png)

## Getting Started

ZKey needs Android 11 or later on an arm64 device.

1. Install `com.cysharp.zkey.apk` from the Assets section of the
   [Releases](https://github.com/Cysharp/ZKey/releases/latest) page. If you want to manage
   versions, use [Obtainium](#installing-and-updating-with-obtainium) instead.
2. Open ZKey and follow the setup steps: enable the keyboard, then switch to it.
3. Optional, for the features that use Zenz: download `zenz-v3.5-xsmall-Q8_0.gguf` from the
   same release, tap **Add the Zenz model** in ZKey and choose the file. ZKey copies it into
   its own storage, so the downloaded file can be deleted afterwards.

For details on how to use it, please see the [Japanese ReadMe](README.ja.md).

### Installing and updating with Obtainium

ZKey is distributed through GitHub Releases only.
[Obtainium](https://github.com/ImranR98/Obtainium/) installs an app straight from its
releases page and tells you when a new version is out.

1. Install Obtainium.
2. Tap **Add App**, enter `https://github.com/Cysharp/ZKey` as the App Source URL and tap
   **Add**.
3. Tap **Install**. The first time, Android asks you to allow Obtainium to install apps.

From then on Obtainium offers every new release as an update. All releases are signed with the
same key, so an update installs over the previous version and keeps the settings, the user
dictionaries, the learned words and the Zenz model. Obtainium handles the APK only: the model
is the one-time manual step above.

## Build

Needs the .NET 11 SDK with the `android` workload and the Android SDK. ZenzInfer is a
submodule, so clone with it:

```
git clone --recursive https://github.com/Cysharp/ZKey.git
```

In a clone made without `--recursive`, run `git submodule update --init`.

```
dotnet build src/ZKey -c Release
```

The APK is `src/ZKey/bin/Release/net11.0-android/com.cysharp.zkey-Signed.apk`. Always measure
and ship the Release build: only that one is compiled ahead of time.

```
dotnet test --project tests/ZKey.Tests
```

### Signing

The release key is not in the repository. Copy `signing.props.example` to `signing.props`
(ignored by git) and point it at the key store, or set `ZKEY_KEYSTORE` and
`ZKEY_KEYSTORE_PASSWORD` on a build machine. Without a key the APK is signed with the Android
debug key and the build says so; such an APK is not for distribution, because a build signed
with the release key cannot be installed over it.

### Releasing

Run the `publish` workflow with the version as its input (`0.2.0`). It builds the APK for
arm64 signed with the release key, which it takes from the repository secrets
`ANDROID_KEYSTORE_BASE64` and `ANDROID_SIGNING_STORE_PASS`, then creates the tag `v0.2.0` and
a GitHub Release with two assets: `com.cysharp.zkey.apk` and the zenz model, which it
downloads from Hugging Face at a fixed revision and checks against its SHA-256.

## Repository

| Path | What |
|---|---|
| `src/ZKey` | The Android app: the keyboard service, its views and the settings screens |
| `src/ZKey.Core` | What needs no Android: romaji, typo candidates, user dictionaries, clipboard history |
| `tests/ZKey.Tests` | Tests of `ZKey.Core`, run on the PC |
| `external/ZenzInfer` | Submodule: the source of the C# binding and of `libzenzinfer.so` |
| `src/ZKey/native` | Prebuilt `libmozc.so` and `libzenzinfer.so`; `PROVENANCE.md` says where they come from, `build-zenzinfer.ps1` builds the latter from the submodule |
| `tools` | `make-words-en.py` makes `src/ZKey/Assets/words-en.txt`, the words offered in English mode, from the AOSP keyboard's word list |

## License

ZKey is licensed under the MIT License.

The APK contains Mozc (BSD 3-Clause) with its dictionary data, ZenzInfer (MIT), the English
word list of the AOSP keyboard (Apache 2.0) and the .NET runtime (MIT); their notices are
shown in the app under "Open-source licenses". The zenz model is not part of the app. It is the work of Miwa Keita, licensed under CC BY-SA 4.0, and is
redistributed unchanged on the Releases page.
