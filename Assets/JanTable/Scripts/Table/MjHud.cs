// JanTable - a mahjong table for VRChat worlds
// Copyright (C) 2026 The JanTable Authors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version, with the additional permission
// given in LICENSE-EXCEPTION.txt.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later

using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace JanTable
{
    /// <summary>
    /// 卓の表示: 席のネームプレート・スコアバー・中央の表示・局の結果のパネル・局の始まりの表示・開始前のパネル（卓のモードと人数）。
    /// パネルとネームプレートはローカルのプレイヤーの方を向く（Y 軸だけ）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjHud : UdonSharpBehaviour
    {
        public MjGame game;
        public MjTable table;
        public MjText text;
        public MjYaku yaku;
        public Text[] scoreText;        // 4。席のネームプレート
        public GameObject[] riichiStick; // 4。席ごとのリーチ棒
        public Transform board;         // 中央のパネル（ローカルのプレイヤーを向く）
        public Text roundText;
        public Text statusText;
        public GameObject resultGo;
        public Text resultText;
        public GameObject startBtnGo;
        public Button startBtn;
        public GameObject nextBtnGo;
        public Transform[] bubbleTf;    // 4。席のネームプレートの全体（椅子の後ろの上。見る人の方を向ける）
        // 卓の中央の窪みの表示（座った視点で見える。ローカルのプレイヤーの席に向けて回す）
        public Transform centerTf;
        public Text centerRound;
        public Text centerInfo;
        public Text[] centerScore;      // 4。手前・右・奥・左（見る人から見た向き）
        public Text panelScores;        // スコアバーの 4 人の点
        public Text legendText;         // スコアバーの下の凡例（東 1 局だけ）
        public GameObject statusBackGo;// 中央のパネルの 2 行目の背景（文が無いときは隠す）
        public GameObject headGo;      // 中央のパネルのヘッダーの背景
        public Transform resultTf;     // 結果のパネル（中央のパネルとは別。座った人には卓の上の手前に傾けて置く）
        public float spectResultHeight = 1.18f; // 見学者の局の結果のパネルの高さ（床から）
        public float spectResultScale = 1.2f;   // 同じく大きさの倍率（0.47×0.28 m）
        public GameObject idleBackGo;  // 開始前のパネルの後ろ全体
        public RectTransform startRt;   // 始めるボタン（終局では結果のパネルの下へ動かす）
        public GameObject bannerGo;     // 局の始まりの表示（「東 2 局」を短く大きく）
        public Text bannerText;
        public float bannerSec = 1.8f;
        public GameObject lineupGo;     // 開始前のパネルの、卓のモードの欄（Lineup）
        public JtMode mode;             // 卓のモード
        public Text modeText;           // 「卓のモード: … 決める人: …」
        public Button modeBtn;          // 切り替え（押せるのは決める人だけ）
        public Text modeBtnLabel;
        public Button lenBtn;           // 局の数の切り替え（押せるのは決める人だけ）
        public Text lenBtnLabel;
        public Text lineupText;         // 座っている人数と、始められるか（開始前のパネルと終局の後に見せる）
        public RectTransform lineupRt;  // モードの欄（終局の見学者は結果のパネルの下へ動かす）
        // 結果のパネルの、上がった人の手牌と上がり牌（小さな牌の絵）
        public RawImage[] winTileImg;   // 24
        public Image winTileFrame;      // 上がり牌の後ろの橙の枠
        public RectTransform resultTextRt;
        public Image[] plateImg;           // 4。席のネームプレートの背景（見学者に近いネームプレートは小さく薄く）
        public GameObject guideBoardBtnGo; // 中央のパネルの「ガイドブック」（座って打つ間は隠す）

        [System.NonSerialized] string[] rankLine;
        [System.NonSerialized] int rankCount;
        [System.NonSerialized] int centerBase = -1;
        [System.NonSerialized] string result = "";
        [System.NonSerialized] float bannerUntil;
        [System.NonSerialized] int lastLeftSec = -1;
        // 和了の行の組み立て（E_Win → E_WinDetail → E_Yaku の順に来る）
        [System.NonSerialized] bool pend;
        [System.NonSerialized] int pendHan, pendLevel, pendGain;
        [System.NonSerialized] int kyoSticks;      // 供託の本数（局の始めの本数＋この局のリーチ）
        [System.NonSerialized] int[] moveDelta;
        [System.NonSerialized] int[] moveAfter;
        [System.NonSerialized] bool moved;
        [System.NonSerialized] bool roundEndSeen;    // E_RoundEnd を読んだか（読むまで「次の局まで」を出さない）
        // 最後の局の結果: 半荘が終わった局の結果を finalRoundSec 秒出してから、「対局終了」と順位に替える。
        // 秒は、パネルが見えた時（カットインの後）から数える
        public float finalRoundSec = 8f;
        [System.NonSerialized] string finalRound = "";
        [System.NonSerialized] float finalUntil = -1f;
        [System.NonSerialized] public string lastMoveText = ""; // 確認用: 【点の移動】の部分
        [System.NonSerialized] int[] winIds;         // 結果のパネルに並べる牌（手牌・副露・上がり牌）
        [System.NonSerialized] int winN = 0;
        [System.NonSerialized] int winTileAt = -1;   // 上がり牌の位置
        [System.NonSerialized] float[] winX;
        [System.NonSerialized] bool inited;
        [System.NonSerialized] public bool dbgTiming;  // 確認用: Refresh の段階ごとの時間（計測用）
        [System.NonSerialized] public float[] dbgMs = new float[6]; // 0 ネームプレート・パネル・中央 1 結果の SetActive 2 結果の文と置き場所 3 上がった手 4 パネルの点 5 ネームプレートの表示
        float DbgLap(int i, float t0) { float t1 = Time.realtimeSinceStartup * 1000f; dbgMs[i] = t1 - t0; return t1; }

        public void Init()
        {
            if (inited) return;
            inited = true;
            rankLine = new string[4];
            moveDelta = new int[4];
            moveAfter = new int[4];
            winIds = new int[24];
            winX = new float[24];
            resultGo.SetActive(false);
            if (bannerGo != null) bannerGo.SetActive(false);
        }

        /// <summary>
        /// ロビーの間に、対局で初めて使う表示を 1 回ずつ使っておく（見えない大きさで出して、次の段階で消す）。
        /// 初めて使うフレームだけが重いため。
        /// MjTable.Update がロビーで 1 フレームに 1 段階ずつ呼ぶ。段階が残っていれば true。
        /// </summary>
        public bool PrewarmStep(int step)
        {
            Init();
            if (step == 0)
            {
                if (bannerGo != null) { bannerText.text = MjText.LabelTitle; bannerGo.transform.localScale = Vector3.zero; bannerGo.SetActive(true); }
            }
            else if (step == 1)
            {
                if (bannerGo != null) { bannerGo.SetActive(false); bannerGo.transform.localScale = Vector3.one; }
                if (resultTf != null) resultTf.localScale = Vector3.zero;
                resultGo.SetActive(true);
            }
            else if (step == 2)
            {
                if (winTileImg != null)
                    for (int i = 0; i < winTileImg.Length; i++)
                    {
                        winTileImg[i].gameObject.SetActive(true);
                        winTileImg[i].uvRect = CellRect(i * 4);
                        ((RectTransform)winTileImg[i].transform).anchoredPosition = new Vector2(i * 30f, -193f);
                    }
                if (winTileFrame != null) winTileFrame.gameObject.SetActive(true);
                if (!resultGo.activeSelf) resultGo.SetActive(true); // 間の Refresh で消されていても、結果のパネルの中で使う
            }
            else if (step == 3)
            {
                if (bannerGo != null && bannerGo.transform.localScale.x < 0.5f) { bannerGo.SetActive(false); bannerGo.transform.localScale = Vector3.one; }
                if (winTileImg != null) for (int i = 0; i < winTileImg.Length; i++) winTileImg[i].gameObject.SetActive(false);
                if (winTileFrame != null) winTileFrame.gameObject.SetActive(false);
                resultGo.SetActive(false);
                if (resultTf != null) resultTf.localScale = Vector3.one;
                return false;
            }
            return true;
        }

        bool LocalSeatedPlaying()
        {
            int ls = table.localSeat;
            return ls >= 0 && game.phase != MjGame.P_Idle;
        }

        /// <summary>
        /// 席の名前。自分の席は「あなた」。対局中はその席で打っている人の名前（抜けた席は「空席・自動」）、
        /// 対局の前は座っている人の名前（だれも座っていなければ「空席」）。
        /// </summary>
        public string SeatName(int s)
        {
            if (s < 0 || s > 3) return "";
            if (s == table.localSeat) return MjText.LabelYou;
            NetTable net = table.net;
            if (net == null) return MjText.LabelEmpty;
            if (game.phase != MjGame.P_Idle && table.Running())
            {
                int pid = net.GetSeatPlayer(s);
                if (pid <= 0) return MjText.LabelAbsent;
                VRCPlayerApi pl = VRCPlayerApi.GetPlayerById(pid);
                if (pl != null && pl.IsValid()) return pl.displayName;
                return MjText.LabelGone;
            }
            if (game.phase != MjGame.P_Idle)
            {
                // 終局の後: 最後の対局で打っていた人の名前（もう居なければ「抜けた人」）
                int pid = net.GetSeatPlayer(s);
                if (pid > 0)
                {
                    VRCPlayerApi pl = VRCPlayerApi.GetPlayerById(pid);
                    if (pl != null && pl.IsValid()) return pl.displayName;
                    return MjText.LabelGone;
                }
            }
            if (s < net.seats.Length && net.seats[s] != null && net.seats[s].OccupantValid())
            {
                VRCPlayerApi pl = VRCPlayerApi.GetPlayerById(net.seats[s].GetOccupant());
                if (pl != null && pl.IsValid()) return pl.displayName;
            }
            return MjText.LabelEmpty;
        }

        public void Refresh()
        {
            Init();
            bool tm = dbgTiming;
            float tq = tm ? Time.realtimeSinceStartup * 1000f : 0f;
            int ph = game.phase;
            bool running = ph != MjGame.P_Idle;
            bool seated = table.localSeat >= 0 && running;
            for (int s = 0; s < 4; s++)
            {
                string w = running ? text.Wind((s - game.dealer + 4) % 4) + (s == game.dealer ? "・" + MjText.LabelDealer : "") + "  " : "";
                string rii = running && game.riichi[s] ? "  " + MjText.BtnRiichi : "";
                // 座っている人にはネームプレートの点を隠す（点はスコアバーにある）
                string sc = seated ? "" : "\n" + (running ? game.scores[s].ToString() : "25000") + MjText.LabelPoint;
                scoreText[s].text = w + SeatName(s) + rii + sc;
                bool stick = running && ph != MjGame.P_GameEnd && ph != MjGame.P_RoundEnd && game.riichi[s];
                if (riichiStick[s].activeSelf != stick) riichiStick[s].SetActive(stick);
            }
            if (!running)
            {
                roundText.text = MjText.LabelTitle;
                statusText.text = MjText.LabelIdle;
            }
            else
            {
                // 終局の後は局の名前を残さない（結果のパネルの見出しの「対局終了」と重なるため）
                roundText.text = ph == MjGame.P_GameEnd ? MjText.LabelTitle : text.RoundName(game.roundIndex)
                    + (game.honba > 0 ? "   " + game.honba + " " + MjText.LabelHonba : "")
                    + (game.kyotaku > 0 ? "   " + MjText.LabelKyotaku + " " + game.kyotaku : "");
                statusText.text = "";
            }
            // 対局中に立った人へ: 座り直せば続けられる（standGraceSec の後は抜けた席になり、既定の操作で進む）
            int grace = table.StandGraceLeft();
            if (grace > 0) statusText.text = MjText.StandGracePre + grace + MjText.StandGracePost;
            // 座って打っている間は、中央のパネルのヘッダー（局）を隠す（局は卓の中央の表示で分かる）。結果・開始前・見学者には出す
            bool seatedPlay = seated && grace <= 0 && ph != MjGame.P_RoundEnd && ph != MjGame.P_GameEnd;
            if (headGo != null && headGo.activeSelf == seatedPlay) headGo.SetActive(!seatedPlay);
            bool gb = !seated || ph == MjGame.P_GameEnd; // 座って打つ間はパネルの「ガイド」を使う（終局ではパネルが消えるので中央のパネルに出す）
            if (guideBoardBtnGo != null && guideBoardBtnGo.activeSelf != gb) guideBoardBtnGo.SetActive(gb);
            if (roundText.gameObject.activeSelf == seatedPlay) roundText.gameObject.SetActive(!seatedPlay);
            bool sb = statusText.text.Length > 0 && !seatedPlay;
            if (statusBackGo.activeSelf != sb) statusBackGo.SetActive(sb);
            if (statusText.gameObject.activeSelf != sb) statusText.gameObject.SetActive(sb);
            RefreshCenter(running);
            bool showStart = ph == MjGame.P_Idle || ph == MjGame.P_GameEnd;
            if (startBtnGo.activeSelf != showStart) startBtnGo.SetActive(showStart);
            // 「始める」は 4 人そろって、席を移った直後でないときだけ押せる
            if (startBtn != null) startBtn.interactable = table.CanStart();
            // 終局: 見学者は結果のパネルが中央のパネルの上の方に出るので、モードの欄と始めるボタンを結果のパネルの下へ。座った人は結果のパネルが手前にあるので元の位置
            bool endSpect = ph == MjGame.P_GameEnd && !seated;
            startRt.anchoredPosition = new Vector2(0f, endSpect ? -95f : 36f); // JtSceneBuild の「始める」と同じ
            if (lineupRt != null) lineupRt.anchoredPosition = new Vector2(0f, endSpect ? -270f : -110f);
            if (idleBackGo != null && idleBackGo.activeSelf != (ph == MjGame.P_Idle)) idleBackGo.SetActive(ph == MjGame.P_Idle);
            // 卓のモードと人数: 開始前と、終局の後（もう 1 回の前に選び直せる）
            bool showLineup = ph == MjGame.P_Idle || ph == MjGame.P_GameEnd;
            if (lineupGo != null)
            {
                if (lineupGo.activeSelf != showLineup) lineupGo.SetActive(showLineup);
                if (showLineup && mode != null && modeText != null)
                {
                    // 卓のモードと決める人（インスタンスのオーナー、居なければマスター）
                    VRCPlayerApi ctl = mode.Settled() ? mode.Controller() : null;
                    int md = mode.GetMode();
                    int ln = mode.GetLength();
                    modeText.text = (md == JtMode.Mode_Beginner ? MjText.ModeBeginner : MjText.ModeNormal) + "\n" + text.LengthName(ln) + "\n" + MjText.ModeWho + (!mode.Settled() ? MjText.ModeWhoWait : (ctl != null ? ctl.displayName : "-"));
                    bool can = mode.LocalCanControl() && !table.Running();
                    if (modeBtn != null && modeBtn.interactable != can) modeBtn.interactable = can;
                    // 押すと次のモード（ふつう ⇔ 初心者）
                    if (modeBtnLabel != null) modeBtnLabel.text = md == JtMode.Mode_Normal ? MjText.BtnModeBeginner : MjText.BtnModeNormal;
                    if (lenBtn != null && lenBtn.interactable != can) lenBtn.interactable = can;
                    if (lenBtnLabel != null) lenBtnLabel.text = text.LengthButton(ln);
                }
                if (showLineup && lineupText != null)
                {
                    // 座っている人数と、足りない人数
                    int n = table.SeatedCount();
                    int need = table.PlayersToStart();
                    string lt = MjText.LabelSeatedPre + n + " / " + need + MjText.LabelSeatedPost;
                    if (n < need) lt = lt + "\n" + MjText.LabelNeedPre + (need - n) + MjText.LabelNeedPost;
                    lineupText.text = lt;
                }
            }
            // 「次の局へ」は卓の人が 1 人のときだけ（押すまで待つ）。2 人以上は自動で進む
            // 押せるのは座っているその 1 人だけ（見学者には出さない。待っている間の秒数も出さない）
            bool showNext = ph == MjGame.P_RoundEnd && table.SoloWait() && seated && result.Length > 0;
            if (showNext && table.cutin != null && table.cutin.IsShowing()) showNext = false; // 結果のパネルと同じく、カットインの後に出す
            if (nextBtnGo.activeSelf != showNext) nextBtnGo.SetActive(showNext);
            // 座った人の結果のパネルは卓の手前にあるので、ボタンは中央のパネルの下の方（結果のパネルの上の端より上）。見学者は結果のパネルの下
            if (showNext) ((RectTransform)nextBtnGo.transform).anchoredPosition = new Vector2(0f, seated ? -150f : -360f);
            bool showRes = (ph == MjGame.P_RoundEnd || ph == MjGame.P_GameEnd) && result.Length > 0;
            // カットインが出ている間は、結果・順位のパネルを出さない（重なって上がりの中身と順位が読めないため）
            if (showRes && table.cutin != null && table.cutin.IsShowing()) showRes = false;
            if (tm) tq = DbgLap(0, tq);
            if (resultGo.activeSelf != showRes) resultGo.SetActive(showRes);
            if (tm) tq = DbgLap(1, tq);
            if (showRes && ph == MjGame.P_GameEnd && finalRound.Length > 0 && finalUntil < 0f) finalUntil = Time.time + finalRoundSec;
            if (showRes) { lastLeftSec = -1; resultText.text = ResultBody(); PlaceResult(seated); }
            if (tm) tq = DbgLap(2, tq);
            PlaceWinTiles(showRes && (ph == MjGame.P_RoundEnd || FinalHolding()));
            if (tm) tq = DbgLap(3, tq);
            RefreshPanelScores(running);
            if (tm) tq = DbgLap(4, tq);
            // 結果のパネルが出ている間は、席のネームプレートを隠す（パネルに透けて重なるため）。自分の席のネームプレートも隠す
            for (int s = 0; s < 4; s++)
            {
                bool on = !showRes && s != table.localSeat;
                if (bubbleTf[s].gameObject.activeSelf != on) bubbleTf[s].gameObject.SetActive(on);
            }
            if (tm) DbgLap(5, tq);
        }

        // 結果のパネルの下部に、上がった人の手牌（副露を含む）と上がり牌を並べる。無い（流局など）ときは文だけをパネルいっぱいに
        void PlaceWinTiles(bool show)
        {
            if (winTileImg == null) return;
            bool on = show && winN > 0;
            for (int i = 0; i < winTileImg.Length; i++)
            {
                bool v = on && i < winN;
                if (winTileImg[i].gameObject.activeSelf != v) winTileImg[i].gameObject.SetActive(v);
                if (!v) continue;
                winTileImg[i].uvRect = CellRect(winIds[i]);
                ((RectTransform)winTileImg[i].transform).anchoredPosition = new Vector2(winX[i], -193f);
            }
            bool fr = on && winTileAt >= 0 && winTileFrame != null;
            if (winTileFrame != null)
            {
                if (winTileFrame.gameObject.activeSelf != fr) winTileFrame.gameObject.SetActive(fr);
                if (fr) ((RectTransform)winTileFrame.transform).anchoredPosition = new Vector2(winX[winTileAt], -193f);
            }
            if (resultTextRt != null)
            {
                // 牌の行（下の 64px）の分だけ文の枠を上へ縮める
                resultTextRt.anchoredPosition = new Vector2(0f, on ? 30f : 0f);
                resultTextRt.sizeDelta = new Vector2(740f, on ? 380f : 440f);
            }
        }

        Rect CellRect(int id)
        {
            int cell = id < 0 ? 37 : (id == 16 ? 34 : (id == 52 ? 35 : (id == 88 ? 36 : id / 4)));
            float w = 0.125f, h = 0.16796875f;
            return new Rect((cell % 8) * w, 1f - (cell / 8 + 1) * h, w, h);
        }

        /// <summary>和了の牌の並び（E_Win を読んだ時の盤面から）。最初の和了者だけ（頭ハネなので 1 人）。</summary>
        public void ResultWinHand(int seat, int winId)
        {
            Init();
            if (winN > 0 || seat < 0 || seat > 3) return;
            int n = game.handLen[seat];
            int[] tmp = new int[14];
            int m = 0;
            bool skipped = false;
            for (int i = 0; i < n && i < 14; i++)
            {
                int id = game.hand[seat * 14 + i];
                if (!skipped && id == winId) { skipped = true; continue; } // ツモは手に入っているので外して最後に置く
                int j = m;
                while (j > 0 && tmp[j - 1] > id) { tmp[j] = tmp[j - 1]; j--; }
                tmp[j] = id;
                m++;
            }
            float W = 33f;   // 牌 32px ＋ 隙間 1
            float x = 0f;
            int k = 0;
            for (int i = 0; i < m && k < 24; i++) { winIds[k] = tmp[i]; winX[k] = x; x += W; k++; }
            int mc = game.meldCount[seat];
            for (int mm = 0; mm < mc; mm++)
            {
                x += 10f;
                for (int j = 0; j < 4; j++)
                {
                    int id = game.meldIds[seat * 16 + mm * 4 + j];
                    if (id < 0 || k >= 24) continue;
                    winIds[k] = id; winX[k] = x; x += W; k++;
                }
            }
            x += 16f;
            winTileAt = -1;
            if (winId >= 0 && k < 24) { winIds[k] = winId; winX[k] = x; winTileAt = k; x += W; k++; }
            // 中央に寄せる（牌の中心で数えた幅）
            float off = -(x - W) * 0.5f;
            for (int i = 0; i < k; i++) winX[i] += off;
            winN = k;
        }

        [System.NonSerialized] bool resultSeated;
        [System.NonSerialized] public bool hanNoteShown;   // 「翻」の一言を出したか（MjTable が半荘の始めに戻す）
        [System.NonSerialized] bool[] noteShown;            // 役ごとの一言を出したか

        /// <summary>新しい半荘（「翻」と役ごとの一言を出し直す）。</summary>
        public void ResetNotes()
        {
            hanNoteShown = false;
            drawNoteShown = false;
            kyoNoteShown = false;
            honbaNoteShown = false;
            noteShown = new bool[MjYaku.YakuKinds];
        }
        [System.NonSerialized] bool kyoNoteShown;   // 「場のリーチ棒」の一言を出したか
        [System.NonSerialized] bool honbaNoteShown; // 「本場」の一言を出したか

        // 座った人: 自分の席の側、卓の中心から 0.22 m 手前・高さ 1.10 m に、上を奥へ 35° 傾けて置く。
        // 見学者: 中央のパネルと同じ位置（少し下）で、中央のパネルと同じく見る人の方を向く（Tick）
        void PlaceResult(bool seated)
        {
            if (resultTf == null) return;
            resultSeated = seated;
            if (seated)
            {
                Quaternion r = Quaternion.Euler(0f, -table.localSeat * 90f, 0f);
                // 高さ 1.10: 結果のパネルの下（約 1.02）は、座った視点から向かいの開いた手牌を見る線（約 0.96）より上
                resultTf.position = board.parent.position + r * new Vector3(0f, 1.10f, -0.22f);
                resultTf.rotation = r * Quaternion.Euler(35f, 0f, 0f);
                resultTf.localScale = Vector3.one;
            }
            else if (game.phase == MjGame.P_RoundEnd)
            {
                // 見学者の局の結果: 卓の中央の上に、見る人の方へ傾けて置く（Tick が毎フレーム向けなおす）
                resultTf.localScale = Vector3.one * spectResultScale;
                VRCPlayerApi lp = Networking.LocalPlayer;
                if (lp != null) PlaceSpectRound(lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position);
                else { resultTf.position = board.parent.position + Vector3.up * spectResultHeight; resultTf.rotation = board.rotation; }
            }
            else
            {
                // 終局は結果のパネルを中央のパネルの位置で少し上げて、下にモードの欄と「始める」を出す（もう 1 回の前に選び直せる）
                resultTf.position = board.position + new Vector3(0f, 0.16f, 0f); // 中央のパネルのヘッダーにかからない高さ
                resultTf.rotation = board.rotation;
                resultTf.localScale = Vector3.one * 1.4f;
            }
        }

        // 見学者の局の結果のパネル: 卓の中央の上 spectResultHeight に置き、見る人の目へ向ける（上下の傾きは 10〜50° に収める）
        void PlaceSpectRound(Vector3 head)
        {
            Vector3 p = board.parent.position + Vector3.up * spectResultHeight;
            resultTf.position = p;
            Vector3 d = p - head;
            Vector3 h = d; h.y = 0f;
            if (h.sqrMagnitude < 0.0001f) return;
            float pitch = Mathf.Atan2(-d.y, h.magnitude) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, 10f, 50f);
            resultTf.rotation = Quaternion.LookRotation(h.normalized, Vector3.up) * Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>終局の結果のパネルに、まだ最後の局の結果を出している間か（パネルが見えるまでは秒を数えない）</summary>
        public bool FinalHolding()
        {
            return finalRound.Length > 0 && (finalUntil < 0f || Time.time < finalUntil);
        }

        string ResultBody()
        {
            if (game.phase == MjGame.P_GameEnd)
            {
                if (FinalHolding()) return finalRound + MjText.ResFinalSoon;
                string body = result;
                for (int i = 0; i < 4; i++) if (rankLine[i] != null && rankLine[i].Length > 0) body = body + rankLine[i] + "\n";
                return body;
            }
            string r = result;
            float left = table.ResultSecondsLeft();
            // E_RoundEnd を読むまでは、前の局の時刻で数えてしまうので出さない
            if (roundEndSeen && left >= 0f)
            {
                int n = (int)Mathf.Ceil(left);
                lastLeftSec = n;
                r = r + "\n" + MjText.ResNextIn + n + MjText.LabelSec + "";
            }
            return r;
        }

        /// <summary>パネルを描き直した後に呼ぶ: 待ちの行と自風・場風の行（同じ行）を、パネルの今の待ちで選び直す
        /// （hud.Refresh はパネルより 1 フレーム先に走るので、前の待ちを見て行がずれるため）</summary>
        public void RefreshPanelLine()
        {
            RefreshPanelScores(game.phase != MjGame.P_Idle);
        }

        // スコアバー: 自分から見た並び（自分・右・向かい・左）で 4 人の点
        void RefreshPanelScores(bool running)
        {
            if (panelScores == null) return;
            int b = table.localSeat;
            // 凡例は半荘の最初の 3 手番だけ。待ちの行（同じ行）が出ているときは待ちを優先
            MjPanel pn = table.panel;
            bool waitShown = pn != null && pn.lastWait.Length > 0;
            bool legend = running && b >= 0 && pn != null && pn.humanTurns <= pn.promptFirstTurns && !waitShown;
            // 凡例の後は同じ行に自風・場風。待ちの行が出ているときは待ちを優先
            bool windLine = !legend && running && b >= 0 && !waitShown && game.phase != MjGame.P_GameEnd;
            bool showLeg = legend || windLine;
            if (legendText != null)
            {
                if (showLeg)
                {
                    // 凡例の間も短い自風・場風の表記を添える
                    string lt = legend ? MjText.LabelLegend + "　｜　" + text.WindShort((b - game.dealer + 4) % 4, game.roundIndex / 4)
                                       : text.WindLine((b - game.dealer + 4) % 4, game.roundIndex / 4);
                    if (legendText.text != lt) legendText.text = lt;
                }
                if (legendText.gameObject.activeSelf != showLeg) legendText.gameObject.SetActive(showLeg);
            }
            if (!running || b < 0) { panelScores.text = ""; return; }
            int ph = game.phase;
            // 本場・供託は 0 のとき出さない。残りの枚数は卓の中央に大きく出す
            string line = "";
            // 実際のドラ: 卓のラベル（DoraLabel）は「ドラ表示」のまま。牌の絵は並べず文字だけ（どちらがドラか迷うため）
            string dr = DoraNames();
            if (dr.Length > 0) line = line + "<color=#FFD24A>" + MjText.LabelDoraIs + dr + "</color>  ";
            if (game.honba > 0) line = line + game.honba + MjText.LabelHonba + " ";
            if (game.kyotaku > 0) line = line + MjText.LabelKyotaku + game.kyotaku + " ";
            if (line.Length > 0) line = line + "｜ ";
            for (int r = 0; r < 4; r++)
            {
                int s = (b + r) % 4;
                // 右・向かい・左ではなく名前で
                string nm = SeatName(s);
                bool turn = (ph == MjGame.P_Turn || ph == MjGame.P_AfterCall) && game.turnSeat == s;
                // 区切りは詰める（供託・リーチの印が入ってもスコアバーの幅 950 に収まるように）
                if (r > 0) line = line + " ／ ";
                // リーチの印は凡例と同じ色（黄）にそろえる。自分の印だけ少し大きく
                string rii = game.riichi[s] ? (r == 0 ? " <color=#FFE699><size=27>●</size></color>" : " <color=#FFE699>●</color>") : "";
                string dl = s == game.dealer ? "<color=#FFD24A>" + MjText.LabelDealer + "</color>" : "";
                line = line + (turn ? "▶" : "") + text.Wind((s - game.dealer + 4) % 4) + dl + " " + nm + " " + game.scores[s] + rii;
            }
            panelScores.text = line;
        }

        /// <summary>今めくれているドラ表示牌から、実際のドラの名前（「四萬」「四萬・白」）。同じ牌が重なれば 1 つにまとめる</summary>
        string DoraNames()
        {
            MjWall w = game.wall;
            if (w == null) return "";
            string r = "";
            bool[] seen = new bool[34];
            int dn = w.doraRevealed;
            for (int i = 0; i < dn && i < 5; i++)
            {
                int id = w.GetDoraIndicator(i);
                if (id < 0) continue;
                int k = id / 4;
                int d;
                if (k < 27) d = (k / 9) * 9 + (k % 9 + 1) % 9;
                else if (k < 31) d = 27 + (k - 27 + 1) % 4;
                else d = 31 + (k - 31 + 1) % 3;
                if (seen[d]) continue;
                seen[d] = true;
                r = r + (r.Length > 0 ? "・" : "") + text.kindName[d];
            }
            return r;
        }

        void RefreshCenter(bool running)
        {
            int ph = game.phase;
            int b = table.localSeat >= 0 ? table.localSeat : 0;
            if (b != centerBase)
            {
                centerBase = b;
                centerTf.localRotation = Quaternion.Euler(0f, -b * 90f, 0f) * Quaternion.Euler(90f, 0f, 0f);
            }
            if (!running)
            {
                centerRound.text = "";
                centerInfo.text = "";
                for (int r = 0; r < 4; r++) centerScore[r].text = "";
                return;
            }
            centerRound.text = text.RoundName(game.roundIndex);
            centerInfo.text = MjText.LabelLeft + " " + game.wall.Remaining();
            bool seated = table.localSeat >= 0;
            for (int r = 0; r < 4; r++)
            {
                int s = (b + r) % 4;
                bool turn = (ph == MjGame.P_Turn || ph == MjGame.P_AfterCall) && game.turnSeat == s;
                centerScore[r].text = seated ? "" : (turn ? "▶" : "") + text.Wind((s - game.dealer + 4) % 4) + " " + game.scores[s] + (game.riichi[s] ? " ●" : "");
                centerScore[r].color = turn ? new Color(1f, 0.85f, 0.2f, 1f) : Color.white;
            }
        }

        // ---- 局の始まりの表示 ----
        public void ShowBanner(string s)
        {
            Init();
            if (bannerGo == null) return;
            bannerText.text = s;
            // 座った人には下げる（約 0.84 m。卓の中央の上、向かいの人の顔より下）。見学者は中央のパネルのヘッダーの位置（約 1.59 m）に重ねる
            bannerGo.transform.localPosition = new Vector3(0f, LocalSeatedPlaying() ? -0.56f : 0.17f, 0f);
            bannerGo.SetActive(true);
            bannerUntil = Time.time + bannerSec;
        }

        // ---- 結果のパネル（イベントから組み立てる） ----
        public void ResultClear()
        {
            Init();
            result = "";
            finalRound = "";
            finalUntil = -1f;
            pend = false;
            moved = false;
            roundEndSeen = false;
            lastMoveText = "";
            winN = 0;
            winTileAt = -1;
            rankCount = 0;
            for (int s = 0; s < 4; s++) { moveDelta[s] = 0; moveAfter[s] = 0; rankLine[s] = ""; }
        }

        public void ResultRoundStart(int sticks) { ResultClear(); kyoSticks = sticks; }
        public void ResultRiichi() { kyoSticks++; }

        /// <summary>だれが・ロン／ツモ（だれから）。翻と点は役の後に出す。</summary>
        public void ResultWin(int seat, int from, int han)
        {
            Init();
            FlushWin();
            string how = from < 0 ? MjText.ResTsumo : MjText.ResRon + MjText.ResFromPre + SeatName(from) + " " + MjText.ResFromPost;
            if (result.Length > 0) result = result + "\n";
            result = result + "" + SeatName(seat) + "　" + how + "\n";
            pend = true;
            pendHan = han;
            pendLevel = 0;
            pendGain = 0;
        }

        public void ResultDetail(int level, int gain) { pendLevel = level; pendGain = gain; }

        public void ResultYaku(int id, int han)
        {
            string note = text.YakuNote(id);
            // 役の一言は、その役が半荘で初めて出たときだけ（2 回目からは名前と翻だけ）
            if (noteShown != null && id >= 0 && id < noteShown.Length)
            {
                if (noteShown[id]) note = "";
                noteShown[id] = true;
            }
            result = result + "・" + text.YakuName(id) + " " + han + MjText.LabelHan
                + (note.Length > 0 ? "<color=#C2C7CF>　" + note + "</color>" : "") + "\n";
        }

        void FlushWin()
        {
            if (!pend) return;
            pend = false;
            string lv = (pendLevel > 0 && pendLevel < text.levelName.Length) ? "　" + text.levelName[pendLevel] : "";
            int kyo = kyoSticks * 1000;
            if (kyo > pendGain) kyo = 0;
            kyoSticks = 0; // 供託は最初の和了者が受け取る
            // 本場の分も分けて毎回出す（表示の点と受け取った点が合わないと混乱するため）。頭ハネなので本場は上がった 1 人に付く
            int hb = game.honba * 300;
            if (hb > pendGain - kyo) hb = 0;
            string extra = "";
            if (hb > 0) extra = MjText.ResHonbaWord + hb;
            if (kyo > 0) extra = extra + (extra.Length > 0 ? "・" : "") + MjText.ResKyotakuWord + kyo;
            result = result + "合計 " + pendHan + MjText.LabelHan + lv + "　<b>+" + (pendGain - kyo - hb) + MjText.LabelPoint + "</b>"
                + (extra.Length > 0 ? "（" + extra + "）" : "") + "\n";
            // 「翻」の意味は半荘で最初の和了の時だけ 1 回添える
            if (!hanNoteShown) { hanNoteShown = true; result = result + "<color=#C2C7CF>" + MjText.ResHanNote + "</color>\n"; }
            // 場のリーチ棒・本場で点が動いた最初の上がりだけ、意味を 1 行ずつ
            if (kyo > 0 && !kyoNoteShown) { kyoNoteShown = true; result = result + "<color=#C2C7CF>" + MjText.ResKyotakuNote + "</color>\n"; }
            if (game.honba > 0 && !honbaNoteShown) { honbaNoteShown = true; result = result + "<color=#C2C7CF>" + MjText.ResHonbaNote + "</color>\n"; }
        }

        public void ResultScore(int seat, int delta, int after, int reason)
        {
            FlushWin();
            if (seat < 0 || seat > 3) return;
            if (reason == 1 || reason == 2 || reason == 5)
            {
                moveDelta[seat] += delta;
                moveAfter[seat] = after;
                moved = true;
            }
            else if (reason == 3)
            {
                // リーチ棒の −1000 も点の移動に入れる（実際の増減で出す）。これだけでは【点の移動】は出さない
                moveDelta[seat] += delta;
                moveAfter[seat] = after;
            }
        }

        public void ResultDraw(int tenpaiMask)
        {
            FlushWin();
            result = result + "" + MjText.ResDraw + "\n";
            if (tenpaiMask == 0) { result = result + MjText.ResNoTenpai + "\n"; return; }
            for (int s = 0; s < 4; s++) if (((tenpaiMask >> s) & 1) != 0) result = result + SeatName(s) + "  " + MjText.ResTenpai + "\n";
            // 点が動く理由を、半荘で初めての時だけ 1 行
            if (tenpaiMask != 15 && !drawNoteShown) { drawNoteShown = true; result = result + "<color=#C2C7CF>" + MjText.ResDrawNote + "</color>\n"; }
        }
        [System.NonSerialized] bool drawNoteShown;

        public void ResultNagashi(int seat) { FlushWin(); result = result + SeatName(seat) + "  " + MjText.ResNagashi + "\n"; }

        /// <summary>ロンを選んだのに頭ハネで外れた人。</summary>
        public void ResultAtamahane(int seat)
        {
            Init();
            FlushWin();
            result = result + SeatName(seat) + MjText.ResAtamahanePost + "\n";
        }

        public void ResultPao(int seat, int payer)
        {
            FlushWin();
            result = result + SeatName(payer) + MjText.ResPaoPost + "\n<color=#AEB4BE>" + MjText.ResPaoHelp + "</color>\n";
        }

        public void ResultAbort(int reason)
        {
            FlushWin();
            result = result + "" + text.AbortName(reason) + "\n";
            if (reason == MjGame.Abort_Kyuushu || reason <= 0) result = result + "<color=#C2C7CF>" + MjText.ResKyuushuNote + "</color>\n";
        }

        public void ResultRoundEnd()
        {
            FlushWin();
            roundEndSeen = true;
            if (!moved) return;
            string mv = MjText.ResMove + "\n";
            int me = table.localSeat;
            for (int s = 0; s < 4; s++)
            {
                // 点が動いた人は全員出す（リーチ棒の −1000 とテンパイ料の +1000 で差し引き 0 の人も「±0」で出す）
                if (moveDelta[s] == 0 && moveAfter[s] == 0) continue;
                string d = moveDelta[s] > 0 ? "<color=#6FD08A>+" + moveDelta[s] + "</color>" : (moveDelta[s] == 0 ? "±0" : "<color=#FF7B6B>−" + (-moveDelta[s]) + "</color>");
                string line = SeatName(s) + "　" + d + "　→ " + moveAfter[s] + MjText.LabelPoint;
                // 自分の行は大きく太く、印を付ける
                if (s == me) line = "<b>▶ " + line + "</b>";
                mv = mv + line + "\n";
            }
            lastMoveText = mv;
            result = result + mv; // 空行は入れない（パネルに収まるように）
        }

        public void ResultGameEnd(int reason)
        {
            Init();
            FlushWin();
            for (int i = 0; i < 4; i++) rankLine[i] = "";
            rankCount = 0;
            string why = (reason >= 0 && reason < text.endName.Length) ? text.endName[reason] : "";
            finalRound = roundEndSeen && result.Length > 0 && finalRoundSec > 0f ? result : "";
            finalUntil = -1f;
            result = "" + MjText.ResGameEnd + "\n" + (why.Length > 0 ? why + "\n" : "") + "\n";
        }

        /// <summary>順位の行（E_Rank は席の順に来るので、順位の順に並べ直す）。自分の行は強調。</summary>
        public void ResultRank(int seat, int rank, int score)
        {
            Init();
            if (rank < 0 || rank > 3) return;
            bool me = seat == table.localSeat;
            string line = (rank + 1) + MjText.ResRank + "　" + SeatName(seat) + "　" + score + MjText.LabelPoint;
            rankLine[rank] = me ? "<color=#FF8A7A><b>" + line + "</b></color>" : line;
            rankCount++;
        }

        /// <summary>毎フレーム。局の始まりの表示を消す・結果の残り秒・パネルとネームプレートをローカルのプレイヤーに向ける。</summary>
        public void Tick()
        {
            if (!inited) return;
            float now = Time.time;
            if (bannerGo != null && bannerGo.activeSelf && now > bannerUntil) bannerGo.SetActive(false);
            if (resultGo.activeSelf && game.phase == MjGame.P_RoundEnd)
            {
                float left = table.ResultSecondsLeft();
                int n = (roundEndSeen && left >= 0f) ? (int)Mathf.Ceil(left) : -1;
                if (n != lastLeftSec) resultText.text = ResultBody();
            }
            // 最後の局の結果を出し終えたら、「対局終了」と順位に替える
            if (finalUntil >= 0f && now >= finalUntil && finalRound.Length > 0 && game.phase == MjGame.P_GameEnd) { finalRound = ""; Refresh(); }
            VRCPlayerApi lp = Networking.LocalPlayer;
            if (lp == null) return;
            Vector3 head = lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            FaceTo(board, head);
            if (resultTf != null && resultGo.activeSelf && !resultSeated)
            {
                if (game.phase == MjGame.P_RoundEnd) PlaceSpectRound(head);
                else resultTf.rotation = board.rotation;
            }
            bool seatedNow = LocalSeatedPlaying();
            for (int s = 0; s < 4; s++)
            {
                FaceTo(bubbleTf[s], head);
                // 見学者: 見る人に近いネームプレートは小さく・薄く（手前のネームプレートが奥のオブジェクトに重なって大きく出るため）
                Vector3 d = bubbleTf[s].position - head;
                d.y = 0f;
                float dist = d.magnitude;
                float k = seatedNow ? 1f : Mathf.Clamp01((dist - 0.5f) / 1.0f); // 0.5 m 以内で最小、1.5 m 以上で元のまま
                float sc = 0.5f + 0.5f * k;
                // 遠いネームプレート（向かいの席など）は大きくする。1.0 m で元のまま、2.0 m 以上で 1.8 倍
                sc *= 1f + 0.8f * Mathf.Clamp01(dist - 1.0f);
                // 見学者のすぐ前（0.8 m 以内）のネームプレートは隠す（その席の後ろに立っているので名前は要らず、奥のネームプレートに重なるため）
                if (!seatedNow && dist < 0.8f) sc = 0.001f;
                // 座って打っている間は、左右の席のネームプレートを隠す（横に大きく斜めに出て目障りなため。名前と点数はスコアバーにある）
                if (seatedNow && table.localSeat >= 0)
                {
                    int relS = (s - table.localSeat + 4) % 4;
                    if (relS == 1 || relS == 3) sc = 0.001f;
                }
                Vector3 want = new Vector3(sc, sc, sc);
                if ((bubbleTf[s].localScale - want).sqrMagnitude > 0.0001f) bubbleTf[s].localScale = want;
                if (plateImg != null && s < plateImg.Length && plateImg[s] != null)
                {
                    float a = 0.45f + 0.55f * k; // 近くなければ不透明（照明が透けて見えるため）
                    Color pc = plateImg[s].color;
                    if (Mathf.Abs(pc.a - a) > 0.01f) { pc.a = a; plateImg[s].color = pc; Color tc = scoreText[s].color; tc.a = 0.45f + 0.55f * k; scoreText[s].color = tc; }
                }
            }
        }

        void FaceTo(Transform t, Vector3 head)
        {
            Vector3 d = t.position - head;
            d.y = 0f;
            if (d.sqrMagnitude < 0.0001f) return;
            t.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }
    }
}
