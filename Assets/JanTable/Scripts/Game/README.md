# Scripts/Game（局の進行）

`MjGame`（UdonSharpBehaviour、`namespace JanTable`、同期なし）1 つで、半荘（東南戦）を最初から最後まで回す。
Unity の API は使わない。ルールの判定は `Scripts/Rules/` を呼ぶ。
テストは `Tests/GameTests/`（`dotnet run -c Release -- [半荘の数]`）。

## つなぎ方（Inspector）

| 項目 | 入れる物 |
|---|---|
| `wall` `agari` `yaku` `calls` | Rules の 4 つ（`yaku.agari`・`calls.agari` は同じ MjAgari） |
| `autoProceed` | true なら局の結果の次の Tick で次の局へ。false なら `ProceedToNextRound()` を待つ |

使う前に `Init()`。状態は全部 `[System.NonSerialized]`。

## 進め方

1. `ApplyRules(ルールの値)` の後に `StartGame(種, 起家)`。
2. 毎フレーム `Tick()` を 1 回。`QueueAction` で積まれた操作を入れ、分けた段（下の `splitTicks`）を進める。
3. 操作を待っている席は `IsWaitingFor(席)`（= `CanAct(席)`）が true。`GetOptions(席)` で出せる操作の一覧を取り、選ばれた物を `SubmitAction(席, 種類, 引数)` で渡す（合わなければ false で何も起きない）。
4. `phase == P_RoundEnd` で局の結果。`P_GameEnd` で終局（`endReason`、`RankOf(席)`）。

## 状態（phase）

`P_Turn`（ツモの後: 打牌・ツモ・カン・リーチ・九種九牌）・`P_AfterCall`（ポン・チーの直後: 打牌だけ）・`P_Respond`（打牌か加槓への応答待ち）・`P_RoundEnd`・`P_GameEnd`。
手番の席は `turnSeat`。

## 操作（A_*。SubmitAction と GetOptions で共通）

| 種類 | 引数 | 理由の情報（GetOptions の結果） |
|---|---|---|
| `A_Discard` 打牌 | 牌の id | 鳴いた直後は喰い替えの kind（`forbidden[34]`）が出ない。リーチ中はツモった牌だけ |
| `A_Riichi` リーチ（その牌を切って宣言） | 宣言牌の id | `optWaits[optWaitStart[i] .. +optWaitN[i]]` = 切った後の待ちの kind |
| `A_Tsumo` ツモ | 不要 | `optInfoA` 翻・`optInfoB` 符・`optInfoC` もらえる点（本場・供託込み、裏ドラは含まない）・`optYakuId/Han[0..optYakuCount-1]` 役 |
| `A_Ankan` 暗槓 / `A_Kakan` 加槓 | kind | `optReason` = その牌（4 枚 / 1 枚）。加槓は `optInfoA` = 足す副露の番号 |
| `A_Kyuushu` 九種九牌 | 不要 | `optInfoA` = 么九牌の種類の数 |
| `A_Ron` ロン | 不要 | ツモと同じ（翻・符・点・役）＋今の待ち |
| `A_Pon` ポン / `A_Minkan` 明槓 | 不要 | `optReason` = 手の同じ牌 2 枚 / 3 枚 |
| `A_Chi` チー | 順子の先頭の kind | `optReason` = 使う手の 2 枚（上家の打牌だけ） |
| `A_Pass` 何もしない | 不要 | 応答待ちのときだけ出る |

`optReason[i*4 + j]` は牌の id（使わない所は -1）。応答待ちでは、何もできない席は待たない（`respHas[席]` が false）。

### 既定の操作（時間切れ・空いた席。いつ呼ぶかは Net の側で決める）

- `GetDefaultAction(席)` → その席の今の既定の操作の種類（無ければ `A_None`）。引数は `defaultArg`。
  ツモの後（リーチ中も）はツモ切り・鳴いた直後は切れる牌のうち手の並びで最後の物・応答待ちは `A_Pass`。ツモ・ロン・鳴きは選ばない。今の状態だけで決まる。
- `SubmitDefaultAction(席)` → それを `SubmitAction` で入れる（受け付けたら true）。入れた操作は `rec*`・`log*` にふつうの打牌・パスとして積まれるので、再生でも同じになる。進行役が呼ぶ。

### 段を分ける

- `splitTicks`（既定 false）: true にすると、打牌の後の「応答の判定」「応答の決定」「次のツモ」を別々の Tick で進める。結果（イベントの列・`rec*`）は false のときと同じ。
- `HasPendingSteps()`: まだ済んでいない段があるか。true の間は、新しい操作が無いフレームでも毎フレーム `Tick()` を呼ぶこと。その間は `IsWaitingFor`・`CanAct`・`GetOptions`・`GetDefaultAction` が「待っていない」を返す。
- 段の途中で操作が届いたときは、残りの段を先に済ませてから入れる。
- 同期（`Scripts/Net`）では `NetTable.useSplitTicks`（既定 true）で game に入れ、毎フレーム `if (game.HasPendingSteps()) game.Tick();` を呼んでいる。

## 起きたこと（イベントの列）

`evType/evSeat/evA/evB/evC/evD[0..evCount-1]`。表示側は前に読んだ位置から先を読む。種類と中身は `MjGame.cs` の `E_*` の注釈のとおり。
`E_GameEnd` の a（終局の理由）: 0 最後の局の終わり・1 トビ・2 オーラスの和了止め・3 人が居なくなった打ち切り（`End_NoPlayer`）。
盤面そのもの（手牌 `hand/handLen`・副露 `meld*`・河 `rv*`・点 `scores`・リーチ `riichi` など）は public の項目を直接読む。他家の手牌を見せないのは表示側で守る。

## 同期（種＋操作の列）

- 乱数は MjWall（山）の自前の xorshift だけ。
- 受け付けた席の操作は `logSeat/logType/logArg[0..logCount-1]` に積まれる。
- **全部の操作の列** `recSeat/recType/recArg[0..recCount-1]`: 席の操作と卓の操作（`A_Proceed` 次の局へ・`A_EndNoPlayer` 人が居なくなったので打ち切り）を、受け付けた順に積む。卓の同期（`Scripts/Net`）はこれを送る。同じ `StartGame` の引数で `rec*` を全部 `QueueAction` すると、同じ進行になる（GameTests の再生で確認）。
- 進行役でないクライアントは同じ引数で `StartGame` し、届いた操作を `QueueAction(席, 種類, 引数)` で積んで Tick を回す。合わなかった数は `queueRejected`（0 でなければ食い違い）。`QueuePending()` はまだ入っていない数。
- `EndNoPlayer()`: その時の点で終局にする（`rec*` に `A_EndNoPlayer`）。対局中でないなら false。人が居なくなったかは呼ぶ側（NetTable の `endWhenEmpty`）が決める。
- 表示側は、同期を使うときは `Tick`・`ProceedToNextRound`・`SubmitAction` を直接呼ばない（`Scripts/Net/README.md`）。

## ルールの扱い

- 半荘（既定。東風戦・一荘戦も選べる）・西入なし・トビ（0 点未満）で終局（初心者卓を除く）・オーラスの親の和了止め（親が 1 位のとき）。親のテンパイの流局は続ける。
- 応答の優先: ロン（頭ハネ: 放銃者の下家から最初の 1 人）＞ポン・明槓＞チー。全員が決めてから決める。
- リーチ: 門前・1000 点以上・山の残り 4 枚以上・`MjCalls.FindRiichiDiscards` の牌。宣言牌が通ったら成立して供託。
- カン: 暗槓のカンドラはすぐ、明槓・加槓は打牌の後にめくる。加槓は槍槓を聞いてから嶺上へ。カンは全員で 4 回まで。
- 途中流局: 九種九牌・四風連打・四家立直・四開槓。どれも親が続き、本場が 1 増える。供託は持ち越し。
- 流し満貫（満貫のツモと同じ払い。あればテンパイ料は無し）・責任払い（大三元・大四喜。包の役満 1 倍分は、ツモなら責任払いの人が全額、ロンなら放銃者と折半）。
- フリテン: 捨て牌・同巡の見逃し・リーチ後の見逃し。
- 局の数: `lastRound`（3 東風戦・7 半荘・15 一荘戦。既定 7）。`ApplyRules(rules)` が同期の値（bit 0 初心者卓・bit 1〜2 局の数 `Len_Hanchan` 0・`Len_Tonpu` 1・`Len_Iichan` 2）から `beginnerRules` と `lastRound` を入れる。`noTobi`: 初心者卓のほかの扱いは変えずに、トビ無しだけを入れる。
- 初心者卓（`beginnerRules`）: トビの終局をしない。表示側はヒントを多めに出す。ほかのルールは同じ。
- 流局: `MjAgari.IsTenpaiWithMelds` でテンパイを見て 3000 点を分ける。本場が 1 増える。
- 残った供託は終局時に 1 位へ。同点の順位は起家に近い席が上。
