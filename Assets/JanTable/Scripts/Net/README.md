# Scripts/Net（席と同期）

卓 1 つ・4 席を、VRChat の Manual 同期で全員に同じ進行として見せる。4 席とも人が打つ。
決まり: 4 人（`minPlayersToStart`）座ると始められる。対局中に抜けた・立った人の席は空席になり、既定の操作（ツモ切り・鳴かない・和了しない）で進む。空いた席には、対局中でも、他の席に座っていない人が座れる（`CanTakeSeat`）。立った人は `standGraceSec` のうちなら同じ席に座り直せる。人が全員居なくなったら、進行役が `MjGame.EndNoPlayer` で打ち切る（`endWhenEmpty`）。
.NET の模擬は `Tests/NetSim/`（`dotnet run -c Release -- [場面]`）。

## 部品

| ファイル | 数 | Owner | 役目 |
|---|---|---|---|
| `NetTable.cs` | 1 | 卓の進行役 | 対局の見出し・席ごとの人・操作の列の末尾。毎フレーム `MjGame` を動かす（進行役は検証・時間切れ・空席の既定の操作、他の人は再生） |
| `NetSeat.cs` | 4 | 座った人 | 座っている人の番号・その人の最後の操作（対局の番号・通し番号・種類・引数） |
| `NetLogChunk.cs` | 48 | 書いた人（ふつうは進行役） | 操作の列の、埋まった 128 件の区切り。一度書いたら、その対局の間は変えない |
| `NetStartRequest.cs` | 1（省略可） | 頼んだ人 | 進行役でない人の「始める」の頼み（通し番号・どの対局の後か） |
| `JtNetApi.cs` | 1 | ―（同期なし） | VRChat の API の薄い層（Networking・VRCPlayerApi・Time）。.NET の模擬では偽物に差し替える |

## つなぎ方（Inspector）

- `NetTable`: `game`（MjGame。`autoProceed`・`splitTicks`・ルールは NetTable が上書きする）・`seats[4]`・`chunks[48]`・`api`・`startRequest`（NetStartRequest）・`mode`（卓のモード JtMode。無ければ `defaultRules`）。
  既定の値: `minPlayersToStart` 4・`standGraceSec` 10（立った人の席を空席にするまで）・`absentActionDelay` 0.5（空席の既定の操作を入れるまでの秒数）・`endWhenEmpty` true・`roundEndSeconds` 8（局の結果を見せる秒数）・`sendInterval` 0.2・`replayMaxPerFrame` 16・`replayBudgetMs` 3・`replayLivePerFrame` 1・`replayCatchUpLag` 8・`repairDelay` 3・`turnTimeSolo` 0・`turnTimeMulti` 60・`useSplitTicks` true・`soloWaitProceed` true。
- `NetSeat[s]`: `table`・`api`・`seatIndex` = s。`NetLogChunk[k]`: `table`。
- 同期する 4 種（`NetTable`・`NetSeat`・`NetLogChunk`・`NetStartRequest`）は同じ GameObject に置かない（Owner が別になるため）。同期の方式は 4 種が Manual、`JtNetApi` と `MjGame` は None。

## 表示側（Scripts/Table）とのつなぎ方

- `MjGame.Tick()` と `ProceedToNextRound()` を表示側で呼ばない。NetTable が毎フレーム呼ぶ。
- 人の操作は `netTable.Submit(席, 種類, 引数)`。戻り値 true は「送った」。進行役が受け取るまで、同じ席からは次を送れない。
- 操作のボタンを出す条件は `netTable.CanLocalSubmit(席) && !seats[席].HasPending()`。`GetOptions` は自分の MjGame で呼ぶ。
- 自分の席は `netTable.LocalSeat()`（-1 は見学）。手牌を見せるのはこの席だけ。
- 座る・立つ・始める: `SitLocal(席)`・`StandLocal()`・`RequestStart()`。座れるのは `CanChangeSeats()`（対局中でない）か `CanTakeSeat(席)`（対局中の空席・自分の席）のとき。始められるのは `CanStart()`（`SeatedCount() >= minPlayersToStart`）のとき。足りなければ進行役が断る（`statStartRefused`）。
- 状態: `GetState()`（`S_Lobby` 0・`S_Playing` 1・`S_Ended` 2）・`GetSeatPlayer(席)`（その席で打っている人の番号。0 は空席）。
- 描き直し: `netTable.viewEpoch` が変わったら、`MjGame` が作り直された。イベントの列を 0 から読み直す。
- 追いつき中: `IsCatchingUp()` が true の間は、演出を省いて今の盤面だけを描く。
- 時間切れ: 残り時間は `GetTurnTimeLeft(席)`（無ければ -1）、上限は `GetTurnTimeLimit()`（0 は無し）。切れた時の操作は進行役が入れる。
- 次の局へ: 卓の人が 1 人で `soloWaitProceed` なら、局の結果で `RequestProceed()` を待つ（`IsWaitingProceed()`・`CanRequestProceed()`）。2 人以上は `roundEndSeconds` で自動。
- 卓のモード: 始めるとき、進行役が `mode.GetRules()`（無ければ `defaultRules`）を同期の `sRules` に写し、全員が `game.ApplyRules(sRules)` を入れてから再生する。`sRules` は bit 0 初心者卓・bit 1〜2 局の数。

## 同期の決まり

### 何を誰が送るか

| 物 | 送る人 | 中身 | 送る時 |
|---|---|---|---|
| NetTable | 進行役 | 対局の番号・状態・種・起家・席ごとの人・席ごとの受け取った通し番号・列の件数・区切りの数・列の末尾（int[128]）・時間切れ（番のキー・始まりの時刻・上限）・受け取った「始める」の通し番号・ルール | 列が増えた・状態が変わった時。`sendInterval` より短い間はまとめる |
| NetSeat | 座った人 | 座っている人・対局の番号・通し番号・種類・引数・番のキー・版の番号 | 座る・立つ・操作の時 |
| NetLogChunk | 進行役（欠けていれば再生済みの人） | 対局の番号・区切りの番号・128 件 | 128 件ごとに 1 回 |

- 操作 1 件 = int 1 つ: `席(2 ビット) | 種類(4 ビット)<<2 | (引数+1)(8 ビット)<<6`。種類は `MjGame.A_*`。
- 列の容量: 128 × 48 区切り ＋ 末尾 128 件。足りなくなったら `overflow` が true になり、見学者が止まる。

### 流れ

1. 座る: 席の物の Owner になり、自分の番号を書く。
2. 始める: 進行役が、席の物のうち「座っている人が居て、その物の Owner でもある」席を数え、4 席そろっていれば始める。種は乱数、起家は種から。対局の番号を 1 増やし、列を空にする。
3. 対局中:
   - 進行役: 席の人が居なくなった・立った（`standGraceSec` 秒たってから）を毎フレーム見て、その席を空席（人の番号 0）にする。空席の番では `absentActionDelay` 秒後に `MjGame.SubmitDefaultAction`（列にはふつうの打牌・パスとして入る）。空席に新しく座った人が居れば、その席の人にする（`statSeatTaken`）。席の物の新しい操作を `SubmitAction` で検証して列に足す。局の結果は `roundEndSeconds` 見せてから `ProceedToNextRound`（列に `A_Proceed`）。
   - 他の人: 届いた列を自分の `MjGame` に `QueueAction` で入れて再生する。
4. 終局で状態が「終わった」になり、また座れる。

### 時間切れ

- 秒数: `turnTimeSolo` = 0（卓の人が 1 人なら無し）・`turnTimeMulti` = 60（2 人以上）。
- 時計はサーバーの時刻（全員で同じ）。進行役が、人の席ごとに「番のキー」（番が始まった時の列の件数）と「始まりの時刻」を同期する。上限を過ぎたら `MjGame.SubmitDefaultAction(席)`。
- 時間切れを入れるのは進行役だけ。人の操作は時間切れより先に読む。人の操作には番のキーを付けて送り、今の番のキーと違えば捨てる。
- 席の物には「版の番号」を付ける。古い状態が後から届いても、版が小さければ捨てる。版の番号が届く前の席には座らない（`NetSeat.Sit` の `IsKnown`）。

### 居なくなった場合・食い違い

- 進行役が抜けた: VRChat が卓の Owner を移す。新しい進行役は、自分の `MjGame` が同期の列の最後まで入るのを待ってから続ける。同期が落ち着く前（`api.NetworkSettled()` が false）は進行役の処理をしない。
- 進行役が送る前に抜けた操作: 人の操作は、席の物の通し番号が「受け取った番号」より大きいまま残るので、新しい進行役が読み直す。
- 食い違いの検出: 届いた末尾・区切りと、自分が入れた列を比べる。違えば自分の `MjGame` を最初から作り直す（`statResync`・`viewEpoch`）。
- 区切りが欠けた: 進行役はすぐ、他の人は `repairDelay` 秒待ってから、再生済みならその区切りを書き直す。持っていなければ進行役に送り直しを頼む（`NetResendChunks`）。
- 同じ人が 2 つの席に見える: 先の席だけを人の席にする。

## UdonSharp と VRChat の同期の制約

- 同期の変数の型: `int`・`int[]` だけを使う（配列の長さを途中で変えない）。
- `SendCustomNetworkEvent` は引数なしの public メソッドだけを使う（`NetRequestStart`・`NetResendChunks`）。テスト用の public メソッドは `_` 始まりにして、ネットワークのイベントで呼ばれないようにしてある。
