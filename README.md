# JanTable

VRChat のワールドに置く、4 人で打つ麻雀の卓です。UdonSharp で書いています。

- ルール: リーチ麻雀（東風戦・半荘戦・一荘戦）。役・符・点数の計算、鳴き、流局、フリテンなど。
- 同期: 4 つの席、進行役（インスタンスのオーナー）の交代、対局の途中で抜けた席の自動の進行、空いた席への途中からの着席。
- 画面: 手元のパネル、点数と局の表示、局の結果、麻雀を知らない人向けのガイドとヒント。
- 卓のモード: ふつうの卓と、初心者卓（点が 0 を割っても最後まで打つ）。

English summary: JanTable is a 4-player Japanese mahjong (riichi) table for VRChat worlds, written in UdonSharp. It is free software under GPL-3.0-or-later with an additional permission for combining it with the VRChat SDK and Unity. See `LICENSE`, `LICENSE-EXCEPTION.txt` and `docs/GPL-FAQ.md`.

## 必要な物

- Unity 2022.3.22f1
- VRChat Worlds SDK 3.10 系（VCC か ALCOM でこのフォルダをプロジェクトとして追加すると、`Packages/vpm-manifest.json` から入ります）
- フォント Noto Sans JP（Regular・Bold の OTF。`Assets/JanTable/Fonts/README.md` を見てください）
- テストを回す場合だけ: .NET 11 SDK

## 使い方

モデル・牌の絵・効果音はリポジトリに入っています。マテリアルとシーンは同梱のエディタ拡張で作ります。

1. VCC か ALCOM でこのフォルダをプロジェクトとして追加し、SDK を入れる（Resolve）。
2. フォントを `Assets/JanTable/Fonts/` に置く。
3. Unity でプロジェクトを開き、メニューの `JanTable` から次の順に回す。
   1. `1. UdonSharp をコンパイル`
   2. `2. シーンを組み立てる`（`Assets/JanTable/Scenes/JanTable.unity` ができます）

新しく開いたプロジェクトで最初にコンパイルすると、SDK の `Assets/UdonSharp/UtilityScripts` について「Could not retrieve C# class」のエラーが出ることがあります。Unity がそれらのスクリプトをまだコンパイルしていないためで、もう一度コンパイルすると消えます。

batchmode で回す場合は、`-executeMethod JanTable.EditorTools.JtBuild.Compile` の後に `-executeMethod JanTable.EditorTools.JtSceneBuild.Build` を回します。

## フォルダ

| パス | 中身 |
|---|---|
| `Assets/JanTable/Scripts/Rules/` | 山・上がりの形・役と点数・鳴きの判定 |
| `Assets/JanTable/Scripts/Game/` | 局の進行（状態・操作・起きたことの列・再生） |
| `Assets/JanTable/Scripts/Net/` | 同期（席・卓・開始の要求） |
| `Assets/JanTable/Scripts/Table/` | 卓の表示・入力・パネル・ガイド・ヒント |
| `Assets/JanTable/Editor/` | コンパイル・シーンの組み立て・モデルの取り込みの調整・卓のテスト（エディタ拡張） |
| `Assets/JanTable/Shaders/` | UI の重ね描きのシェーダー |
| `Assets/JanTable/Models/`・`Assets/JanTable/Audio/` | モデル・牌の絵・効果音（CC0 1.0。寸法と向きは `docs/models.md`） |
| `Tools/sfx/` | 効果音を作るスクリプト（Python 3） |
| `Tests/` | ルール・局の進行・同期の .NET のテスト |
| `docs/` | ライセンスの Q&A・素材の寸法と向き |

## テスト

Unity を使わずに、`Assets` の .cs をそのまま .NET でコンパイルして回します。

```
dotnet run -c Release --project Tests/RulesTests/RulesTests.csproj
dotnet run -c Release --project Tests/GameTests/GameTests.csproj
dotnet run -c Release --project Tests/NetSim/NetSim.csproj
```

## 確かめていないこと

次の物は VRChat のクライアントでしか確かめられず、まだ確かめていません。

- 4 人で座って始めたとき、全員の盤面が同じになるか
- 進行役が局の途中で抜けても、続きが止まらないか
- 席の人が抜けたとき、その席が自動で進み、空いた席に別の人が座って続けられるか
- 対局の途中に来た人が今の局面に追いつくか
- 2 人が同時に同じ席を押したとき、1 人だけが座るか

## ライセンス

Copyright (C) 2026 The JanTable Authors（`AUTHORS` を見てください）

JanTable は GNU General Public License version 3 またはそれ以降（GPL-3.0-or-later）で配布します。全文は `LICENSE` です。下の素材を除き、このリポジトリのすべてのファイル（設定・文書・テストを含む）と、同梱のエディタ拡張で作るマテリアル・シーンも、このライセンスで扱います。

VRChat SDK・Unity と組み合わせること、組み合わせた物を VRChat にアップロードして配布させること（VRChat の利用規約がそのために求める許諾を VRChat に与えることを含む）について、追加の許可を付けています（`LICENSE-EXCEPTION.txt`）。あわせて、VRChat の規約と仕組みを、GPL の「さらなる制限」（第 10 条）や、GPL の条件と矛盾する条件（第 12 条）とみなさないことも定めています。

JanTable を使ったワールドをアップロードすると、ワールドを訪れた人に対してソースを示す義務が生じます。何をすればよいかは `docs/GPL-FAQ.md` にまとめています。

### 素材（CC0 1.0）

次の素材は、作者が CC0 1.0 Universal で著作権を放棄し、パブリックドメインに提供します。全文は `LICENSE-CC0.txt` です。表記も許可も要らず、JanTable と関係ない物にも自由に使えます。

- `Assets/JanTable/Models/` の `Chair.fbx`・`Room.fbx`・`Table.fbx`・`Tile.fbx`・`TileAtlas.png`
- `Assets/JanTable/Audio/` の `*.wav`

これらと同じフォルダの `.meta`（Unity の取り込みの設定）も CC0 1.0 で扱います。効果音を作るスクリプト `Tools/sfx/synth_sfx.py` はコードとして GPL です。

### フォント

フォント Noto Sans JP は SIL Open Font License 1.1 で、JanTable のライセンスとは別です。リポジトリには含めていません。牌の絵の文字は Noto Sans JP Bold で描いています（フォントで描いた画像は OFL の制限を受けません）。
