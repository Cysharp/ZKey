# ZKey

[![CI](https://github.com/Cysharp/ZKey/workflows/build/badge.svg)](https://github.com/Cysharp/ZKey/actions)
[![Releases](https://img.shields.io/github/release/Cysharp/ZKey.svg)](https://github.com/Cysharp/ZKey/releases)

[English](README.md) | 日本語

C# と .NET 11 で書かれ、Native AOT でコンパイルされたAndroid 用の日本語キーボード（IME）です。QWERTY配列に特化し、フリック入力も12キー配列もありません。Bluetoothキーボードにもフル対応しており、接続時はPCのように入力欄のそばに変換候補が表示されます。

かな漢字変換には [Mozc](https://github.com/google/mozc) を使っています。任意で [zenz](https://huggingface.co/Miwa-Keita/zenz-v3.5-xsmall-gguf) モデルを導入すると、[ZenzInfer](https://github.com/nuskey8/ZenzInfer) が端末上でモデルを動かし、入力しながらのライブ変換、打ち間違いの補正、候補の並べ替えが使えるようになります。アプリは権限をひとつも要求しないので、入力した内容が端末の外に出ることはありません。

![](./docs/keyboard1.png)
![](./docs/keyboard2.png)

## はじめに

Android 11 以降の arm64 端末で動きます。

1. [Releases](https://github.com/Cysharp/ZKey/releases/latest) ページの Assets から `com.cysharp.zkey.apk` をインストールします。バージョンを管理したい場合は、代わりに [Obtainium](#obtainium-でインストールと更新をする) を使ってください。
2. ZKey を開き、セットアップの手順に沿って、キーボードを有効にしてから ZKey に切り替えます。
3. 任意（Zenz を使う機能のため）: 同じリリースから `zenz-v3.5-xsmall-Q8_0.gguf` をダウンロードし、ZKey の **Zenz モデルを導入する** をタップしてそのファイルを選びます。ファイルは ZKey の専用領域にコピーされるので、ダウンロードしたファイルは導入後に削除してかまいません。

### Obtainium でインストールと更新をする

ZKey の配布は GitHub Releases だけです。[Obtainium](https://github.com/ImranR98/Obtainium/) を使うと、リリースページから直接アプリをインストールでき、新しいバージョンが出たときに知らせてくれます。

1. Obtainium をインストールします。
2. **アプリの追加** をタップし、「アプリのソースURL」に `https://github.com/Cysharp/ZKey` を入力して **追加** をタップします。
3. **インストール** をタップします。初回は、Obtainium にアプリのインストールを許可するよう Android から求められます。

以降は、新しいリリースが出るたびに Obtainium が更新として表示します。すべてのリリースは同じ鍵で署名されているので、更新は前のバージョンに上書きされ、設定、ユーザー辞書、学習した単語、Zenz モデルはそのまま残ります。Obtainium が扱うのは APK だけです。モデルの導入は、上の手順 3 を最初に一度行うだけで済みます。

## 使い方

セットアップの指示に従い、ZKeyの有効化と、Zenzモデルを導入します。

![](./docs/keyboard6.png)

QWERTYキーボードは

* カーソル移動 - スペースバーを長押しして上下左右へスライド
* 行頭・行末へ移動 - スペースバーを長押ししたまま、キーボードの左端・右端までスライド
* 日本語/英数の切り替え - スペースバーをフリック
* ひらがな・カタカナで確定 - Enter を長押しして左へスライド
* クリップボード履歴 - 記号キーを長押し
* 単語ごとに削除 - 削除キーを長押しして左へスライド（上の段でまとめて、下の段でカーソルの後ろを削除）
* キーボードを閉じる - 下にスワイプ

で切り替えられます。

削除キーを長押しするとその段がスライダーに変わり、左へ動かした分だけ単語単位で選択されます。指を離すと選択した部分が消え、右へ戻せば取り消せます。

![](./docs/keyboard7.png)

URL のように長い文字列では、スライダーが上の段にも現れます。指を1段上へ動かすごとにスライダー1本分の単語がまとめて選択されるので、上の段で大きく選んでから、左右で細かく調整できます。入力欄に収まりきらない文字列は、選択に合わせて入力欄のほうがスクロールします。

![](./docs/keyboard8.png)

カーソルの後ろに文字があるときは、下の段もスライダーになります。こちらはキーボードの Delete キーにあたり、カーソルの後ろを単語単位で削除します。

変換中に Enter を長押しすると、キーの上に「あ」「ア」が現れます。指を滑らせて選んでから離すと、入力中の文字列がひらがな、またはカタカナで確定されます。スペースバーで変換している途中なら、注目している文節だけがかなになります。一度かなで確定した読みは、ライブ変換でも次からかなで表示されます（候補から漢字を選び直せば元に戻ります）。

![](./docs/keyboard9.png)

英数モードでは、入力中の文字から始まる英単語が候補欄に出ます（`impl` で implemented、implementation など）。タップすると、打ちかけの文字がその単語に置き換わります。タップしない限り、入力した文字が書き換えられることはありません。アポストロフィは打たなくても見つかり（`dont` で don't）、大文字で打ち始めれば候補も大文字になります。2回以上入力した単語は、英単語のリストにないものも含めて候補の先頭に出るようになり、長押しで履歴から削除できます。ユーザー辞書の単語も、英字で始まるもの（読みがかなの MessagePack など）と英字表記は候補に出ます。設定の「英単語の候補」でオフにできます。

Bluetoothキーボードを接続した場合は

* 日本語/英数の切り替え - Ctrl + Space
* 画面キーボードの表示 - Ctrl + Shift + Space
* クリップボード履歴 - Ctrl + Shift + V
* 打ち間違いの補正候補を選ぶ - Tab（Enter で確定）

がショートカットとして割り当てられています。

横持ち時やタブレット端末など、横幅が長い端末では、画面キーボードは分割表示されます。

![](./docs/keyboard5.png)

## License

ZKey is licensed under the MIT License.

The APK contains Mozc (BSD 3-Clause) with its dictionary data, ZenzInfer (MIT), the English
word list of the AOSP keyboard (Apache 2.0) and the .NET runtime (MIT); their notices are
shown in the app under "Open-source licenses". The zenz model is not part of the app. It is the work of Miwa Keita, licensed under CC BY-SA 4.0, and is
redistributed unchanged on the Releases page.
