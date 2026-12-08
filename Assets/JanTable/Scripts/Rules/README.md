# Scripts/Rules（ルールの処理）

Unity の API を使わない純粋な計算（`namespace JanTable`、すべて UdonSharpBehaviour、同期なし）。
.NET のテストは `Tests/RulesTests/`（`dotnet run -c Release`）。

UdonSharp の制約のため、結果は戻り値でなく各部品の項目（`out*`・`decomp*`・`waitKinds` など）に入る。
次の呼び出しで上書きされるので、要る物はすぐコピーする。状態の項目は `[System.NonSerialized]`。初期化は `EnsureInit()`（各メソッドが中で呼ぶ）。

## 部品のつなぎ方（Inspector）

- `MjYaku.agari` と `MjCalls.agari` に、同じ `MjAgari` を入れる。
- `MjWall` は単独で使う。

## データの形

- kind 0〜33（0〜8 萬・9〜17 筒・18〜26 索・27 東 28 南 29 西 30 北 31 白 32 發 33 中）。id 0〜135、kind = id / 4。赤は id 16・52・88。
- counts は手の中（副露を除く）の kind ごとの枚数 `int[34]`。
- 副露の種類: 0 チー・1 ポン・2 明槓・3 暗槓・4 加槓（`MjYaku.M_*`・`MjCalls.C_*`）。先頭の kind はチーなら順子の一番小さい kind。
- 風: 0 東 1 南 2 西 3 北。席の風 = (席 − 親の席 + 4) % 4。

## MjWall（山）

| メソッド | 内容 |
|---|---|
| `Init(int seed)` | 136 枚を種からシャッフル（int だけの xorshift32 ＋ Fisher-Yates）。ドラ表示は 1 枚めくった状態 |
| `int Draw()` | ツモ山から 1 枚（id）。無ければ -1 |
| `int DrawRinshan()` | 嶺上牌を 1 枚（id）。カンの回数が増え、ツモ山の末尾が 1 枚減る。4 回より後は -1 |
| `bool CanKan()` | 嶺上牌が残り、ツモ山に 1 枚以上ある |
| `int RevealKanDora()` | カンドラを 1 枚めくる（めくった後の枚数）。めくる時機は進行側が決める |
| `int Remaining()` | ツモ山の残り（0 になったら次の打牌が河底、最後のツモが海底） |
| `int GetDoraIndicator(i)` / `GetUraIndicator(i)` | i 枚目の表示牌（id）。`doraRevealed` 枚まで |
| `int DoraFromIndicator(kind)` | 表示牌の kind → ドラの kind |
| `int NextRandom()` | 次の乱数（0 以上の int） |

並び: `tiles[0..121]` がツモ山、`tiles[122..135]` が王牌（+0〜3 嶺上・+4,6,8,10,12 ドラ表示・+5,7,9,11,13 裏ドラ表示）。

## MjAgari（和了の形・待ち）

| メソッド | 内容 |
|---|---|
| `bool Decompose(int[] counts)` | 3n+2 枚を分解。全分解を `decompCount`・`decompPair[d]`・`decompMeldType[d*4+i]`（0 順子 1 刻子）・`decompMeldKind[d*4+i]`・`decompMeldN` に。14 枚なら `isChiitoi`・`isKokushi` も |
| `bool IsAgariShape(int[] counts)` | 和了の形か（記録しない速い版） |
| `bool CalcWaits(int[] counts)` | 3n+1 枚の待ちを `waitKinds[0..waitCount-1]`（kind の昇順）に。テンパイなら true。手に 4 枚ある kind は待ちに入れない |
| `bool CalcWaitsWithMelds(int[] counts, int[] meldCounts)` | 同じだが、自分の副露の枚数（`meldCounts[34]`）と合わせて 4 枚になる kind も外す（副露の 4 枚目を待つ空テンパイを外す） |
| `bool IsTenpai(int[] counts)` | テンパイか。待ちを 1 つ見つけたら止めるので速い（`waitKinds` は途中まで） |
| `bool IsTenpaiWithMelds(int[] counts, int[] meldCounts)` | 副露も見る版。**流局のテンパイの判定はこちら** |
| `void MeldsToCounts(meldType[], meldKind[], meldCount, int[] dst)` | 副露から kind ごとの枚数 `dst[34]` を作る（チー 1 枚ずつ・ポン 3・槓 4） |
| `bool IsNormalShape(int[] counts, int total)` | 通常の形（4 面子 1 雀頭から副露の分を引いた物）か。total は枚数 |
| `bool SuitShape(int[] c, int s, int sum)` / `int SuitSum(int[] c, int s)` | 1 色だけで面子（＋雀頭）に分けられるか。速くするための部品 |
| `bool PrecheckNormal(int[] c)` | 色の合計の余りと字牌の枚数で、通常の形になり得るかを 1 回の走査で見る |
| `bool IsWait(int[] counts, int kind)` | その kind で和了の形になるか |
| `bool CheckChiitoi` / `CheckKokushi` | 14 枚の形だけ見る |

再帰なし（自前のスタック）。counts は書き換えない（中で一時的に足し引きして戻す）。

速さの工夫（Udon で待ちの計算を軽くするため）: 色の合計の余りで雀頭の色を絞る。字牌は枚数だけで決める。分解は色ごとに独立に行う。待ちの計算では足した牌の色だけを分け直す。分解の各段の「一番小さい残りの牌」は、前の段の位置から探す。`Decompose`（全分解）だけは役の判定のために全色まとめて分解する。

## MjYaku（役・符・点数）

1. `ResetInput()`
2. 入力: `AddHandId(id)`（手の中の牌。和了牌を含む）、`AddMeld(type, headKind)`＋`AddMeldId(id)`（赤ドラ用）、`AddDoraIndicator(kind)`、`AddUraIndicator(kind)`、項目 `inWinKind`・`inTsumo`・`inSeatWind`・`inRoundWind`・`inRiichi`・`inDoubleRiichi`・`inIppatsu`・`inRinshan`・`inChankan`・`inHaitei`・`inHoutei`・`inTenhou`・`inChiihou`
3. `bool Evaluate()` → 和了できる（形があり、役がある）なら true
4. 結果: `outShape`（形か）・`outValid`・`outHan`（ドラ込み。役満は 13×倍数）・`outFu`・`outYakuman`（倍数）・`outLimit`（`L_None`〜`L_Yakuman`）・`outYakuId[]`/`outYakuHan[]`/`outYakuCount`（ドラ・赤・裏も 1 行ずつ）・`outDora`・`outAka`・`outUra`・`outBase`（基本点）・`outRon`・`outTsumoDealer`・`outTsumoChild`（本場を除く）・`outWaitType`
5. `CalcPayments(winner, loser, dealerSeat, honba, kyoutaku, int[] deltas)` → 点の移動を `deltas[4]` に（loser = -1 はツモ。本場 300／各 100、供託 1000 ずつ和了者へ）

ほかに `GetYakuName(id)`・`HasYaku(id)`・`BasePoints(han, fu)`・`LimitOf(han, fu)`・`Ceil100(x)`・`DoraOf(kind)`。

- 和了牌をどの面子に取るか・どの分解かを全部試し、点（基本点）→ 翻 → 符の順で高い物を採る。
- 役の番号は `MjYaku.Y_*`（0〜41 が役、42 ドラ・43 赤・44 裏）。
- 天和・地和・一発・ダブル立直・海底・河底・嶺上・槍槓は、条件を満たすかを進行側が判断してフラグで渡す（一発は立直のときだけ付く・海底は嶺上と重ならない・河底と槍槓はロンだけ、という条件は中で見る）。
- ロンの判定 = `MjAgari.IsWait` ＋ `MjCalls.IsFuriten` でない ＋ `MjYaku.Evaluate()` が true。

ルールの扱い:
- 数え役満あり（13 翻以上）。切り上げ満貫なし。
- 役満の複合はあり（大四喜＋四暗刻 など）。ダブル役満の形（国士 13 面・四暗刻単騎・純正九蓮・大四喜）は 1 倍。
- 連風牌の雀頭は 4 符。嶺上開花のツモにも 2 符を付ける。
- 喰い平和の形のロン（20 符）は 30 符。
- 裏ドラは立直（ダブル立直）のときだけ数える。役満にはドラを足さない。

## MjCalls（鳴き・フリテン など）

| メソッド | 内容 |
|---|---|
| `bool CanPon(counts, kind, riichi, lastDiscard)` | ポンできるか（立直中・河底は不可、喰い替えしか残らないなら不可） |
| `bool CanMinkan(counts, kind, riichi, lastDiscard, kanAllowed)` | 大明槓（`kanAllowed` は `MjWall.CanKan()`） |
| `int FindChi(caller, discarder, counts, kind, riichi, lastDiscard)` | チーの候補を `chiStarts[0..chiCount-1]`（順子の先頭の kind）に。上家からだけ |
| `bool IsKuikae(callType, calledKind, chiStart, discardKind)` | 鳴いた直後に捨てられない牌か（現物と、チーの両面の筋） |
| `int FindSelfKans(counts, drawnKind, riichi, kanAllowed, meldType[], meldKind[], meldCount)` | 暗槓・加槓の候補を `kanKinds[]`・`kanMeldIndex[]`（加槓はポンの副露の番号、暗槓は -1）に。立直中は暗槓だけ・ツモった牌で・待ちが変わらないときだけ |
| `bool RiichiAnkanKeepsWaits(counts, kind)` | 立直中の暗槓で待ちが変わらないか |
| `int FindRiichiDiscards(counts)` | 切ってテンパイになる kind を `riichiDiscards[]` に（門前・1000 点・残り 4 枚以上は進行側で見る） |
| `RiichiScanBegin()` → `bool RiichiScanStep(counts, maxKinds)` | 上を何回かに分けて回す形。1 回の Step で手にある kind を最大 maxKinds 種試し、全部終わったら true。結果は `riichiCount`・`riichiDiscards` に足されていく。分けている間は counts を変えない |
| `bool IsDiscardFuriten(counts, discardKinds[], n)` | 捨て牌のフリテン（鳴かれた牌も含めて渡す） |
| `bool IsFuriten(counts, discardKinds[], n, sameTurnMissed, riichiMissed)` | 同巡の見逃し・立直後の見逃しの印も合わせて見る。印は進行側が持つ（同巡は自分のツモで消す・立直後は局の終わりまで） |
| `bool IsKamicha(caller, discarder)` | 上家か |
| `bool IsKyuushu(counts)` | 九種九牌か（么九牌 9 種以上） |

- 立直中の暗槓は「待ちの集合が変わらない」で判定（面子の構成が変わるかまでは見ない）。
- 国士無双の暗槓への槍槓は扱わない。カンの回数の上限（4 回で流局・四槓子の扱い）は進行側。
