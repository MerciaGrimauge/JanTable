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

namespace JanTable
{
    /// <summary>
    /// 手牌のパネル（席の前に浮かぶ World Space の Canvas）。ローカルのプレイヤーの席の手牌と、今できる操作だけを出す。
    /// 押した操作は MjTableInput.Submit に渡す。ボタンの onClick は SendCustomEvent("H0".."H13" / "A0".."A7")。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjPanel : UdonSharpBehaviour
    {
        public MjGame game;
        public MjTable table;
        public MjTableInput input;
        public GameObject root;
        public Transform[] anchors;      // 4。席ごとのパネルの位置
        public Text infoText;
        public Text helpText;
        public Button[] handBtn;         // 14
        public RawImage[] handImg;       // 14
        public Image[] handFrame;        // 14（押せる牌の縁）
        public Button[] actBtn;          // 8
        public Text[] actLabel;          // 8
        public RawImage[] actImg;        // 8*4
        public Text[] actSub;            // 8。ボタンのサブラベル
        public RectTransform[] actImgRt; // 8*4。ボタンの牌の画像の位置（枚数に合わせて中央に寄せる）
        public RawImage[] meldImg;       // 16。手牌の列の右の、自分の副露の欄
        public RectTransform[] meldRt;   // 16
        public Image[] meldFrame;        // 16。鳴いた牌の橙の枠（牌の後ろ）
        public Image[] actFrame;         // 8*4。ボタンの牌の画像の橙の枠
        public Image[] actBg;            // 8。ボタンの背景（ロン・ツモは色と大きさで目立たせる）
        public MjHint hint;              // 上がれない理由・役なし注意（表示用の判定）
        public float promptIdleSec = 5f; // 手番でこの秒数操作が無ければ「捨てる牌を…」を出す
        public int promptFirstTurns = 3; // 半荘の最初のこの手番数だけ「捨てる牌を…」を出す
        public float riichiAutoSec = 1f; // リーチ後の上がれないツモを見せてから自動で切るまで
        public float reasonSec = 4f;     // 上がれない理由の一言を出す秒数

        const int HandMax = 14;
        const int ActMax = 8;
        const int A_Cancel = 100;

        [System.NonSerialized] public int shownSeat = -1;
        [System.NonSerialized] public bool riichiMode;
        [System.NonSerialized] public int humanTurns;      // この半荘で自分の打牌の番が来た回数
        [System.NonSerialized] public int autoDiscards;    // 確認用: リーチ後に自動で切った数
        [System.NonSerialized] public string lastInfo = "";
        [System.NonSerialized] public bool lastNoYakuMark; // 確認用: 直近のボタンに「役なし注意」を出したか
        [System.NonSerialized] int waitKey = -1;
        [System.NonSerialized] float waitStart;
        [System.NonSerialized] bool promptByIdle;
        [System.NonSerialized] int ponHelpKey = -1, chiHelpKey = -1, kanHelpKey = -1;
        [System.NonSerialized] string reasonMsg = "";
        [System.NonSerialized] float reasonUntil;
        [System.NonSerialized] int autoKey = -1;
        [System.NonSerialized] float autoAt;
        [System.NonSerialized] bool tsumoNow;
        [System.NonSerialized] int noYakuHelpKey = -1;
        [System.NonSerialized] int lastLeft = -2;
        public Text timerText;           // 時間切れの残り秒（10 秒から）
        public Image[] handDora;         // 14。手牌の牌の、ドラ（赤 5 を含む）の小さな印
        public Image[] actDora;          // 8*4。ボタンの牌の画像の、ドラの印
        public Text waitText;            // テンパイのときの「待ち: 〜」（スコアバーの下の小さな行。凡例と同じ行）
        [System.NonSerialized] public string lastWait = "";   // 確認用
        [System.NonSerialized] public int doraMarks;          // 確認用: 直近に出したドラの印の数
        [System.NonSerialized] int waitLineKey = -2;
        [System.NonSerialized] bool[] doraKind;
        [System.NonSerialized] int respKey = -1;
        [System.NonSerialized] bool noYakuHintShown;
        [System.NonSerialized] string reasonHelp = "";
        [System.NonSerialized] int[] handIds;
        [System.NonSerialized] int handN;
        [System.NonSerialized] int[] oType, oArg, oR0, oR1, oR2, oR3;
        [System.NonSerialized] int oN;
        [System.NonSerialized] int[] bType, bArg;  // ボタンごとの操作
        [System.NonSerialized] bool waiting;
        [System.NonSerialized] bool inited;

        public void Init()
        {
            if (inited) return;
            inited = true;
            handIds = new int[HandMax];
            oType = new int[32]; oArg = new int[32]; oR0 = new int[32]; oR1 = new int[32]; oR2 = new int[32]; oR3 = new int[32];
            bType = new int[ActMax]; bArg = new int[ActMax];
            doraKind = new bool[34];
        }

        /// <summary>役なしの理由を出すとき、半荘で初めてなら 1 行の補足（鳴いた手と門前の手で文を分ける）。2 回目からは空。</summary>
        public string NoYakuHintOnce(int seat)
        {
            if (noYakuHintShown || seat < 0) return "";
            noYakuHintShown = true;
            return game.IsMenzen(seat) ? MjText.ReasonNoYakuHintClosed : MjText.ReasonNoYakuHintOpen;
        }

        // 今めくれているドラ表示牌から、ドラの kind を求める（数牌は 9 の次が 1、風は 東南西北、三元は 白發中 で回る）
        void UpdateDoraKinds()
        {
            for (int k = 0; k < 34; k++) doraKind[k] = false;
            MjWall w = game.wall;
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
                doraKind[d] = true;
            }
        }

        bool IsDora(int id)
        {
            if (id < 0) return false;
            if (id == 16 || id == 52 || id == 88) return true; // 赤 5
            return doraKind[id / 4];
        }

        // 待ちの行（手が変わった時だけ数え直す）
        void RefreshWait(int seat, int drawn)
        {
            if (waitText == null) return;
            if (waitLineKey == game.evCount) return;
            waitLineKey = game.evCount;
            // ツモの後（14 枚）は、リーチ中ならツモった牌を外した 13 枚で見る。リーチしていなければ出さない（何を切るかで変わるため）
            int except = -1;
            int ph = game.phase;
            bool myTurn14 = (ph == MjGame.P_Turn || ph == MjGame.P_AfterCall) && game.turnSeat == seat && game.handLen[seat] % 3 == 2;
            string w = "";
            if (myTurn14 && game.riichi[seat] && drawn >= 0) except = drawn;
            if (!myTurn14 || except >= 0)
            {
                int n = hint != null ? hint.Waits(seat, except) : 0;
                for (int i = 0; i < n; i++) w = w + (i > 0 ? "・" : "") + table.text.kindName[hint.waitKinds[i]];
                // 待ちの全部で役が無いなら添える（鳴いた手だけ。門前はツモで役が付く）
                if (n > 0 && except < 0)
                {
                    bool any = false;
                    for (int i = 0; i < n && !any; i++) if (hint.WaitHasYaku(seat, hint.waitKinds[i])) any = true;
                    if (!any) w = w + MjText.LabelWaitNoYaku;
                }
                // 待ちの牌を自分で捨てていれば添える（フリテン。当たり牌が出てロンできなかった後でないと気付きにくいため）
                if (n > 0 && hint.WaitsInOwnRiver(seat, n)) w = w + MjText.LabelWaitFuriten;
            }
            if (w.Length > 0) w = MjText.LabelWaitPre + w;
            lastWait = w;
            // 待ちの行が出ている間は、自風・場風の行が隠れるので、短い自風・場風の表記を先に添える
            if (w.Length > 0) w = table.text.WindShort((seat - game.dealer + 4) % 4, game.roundIndex / 4) + "　｜　" + w;
            waitText.text = w;
        }

        /// <summary>新しい半荘（最初の数手番の案内・ポン／チーの長い説明を出し直す）。</summary>
        public void ResetHanchan()
        {
            Init();
            humanTurns = 0;
            waitKey = -1;
            ponHelpKey = -1; chiHelpKey = -1; kanHelpKey = -1;
            noYakuHelpKey = -1;
            reasonMsg = "";
            reasonHelp = "";
            autoKey = -1;
            respKey = -1;
            noYakuHintShown = false;
            waitLineKey = -2;
            doraHelpKey = -1;
        }

        /// <summary>上がれない理由など、その場面だけの一言（reasonSec 秒）。help は説明の行に出す 1 行（無ければ空）。</summary>
        public void ShowReason(string msg, string help)
        {
            reasonMsg = msg;
            reasonHelp = help;
            reasonUntil = Time.time + reasonSec;
            Refresh();
        }

        /// <summary>毎フレーム（MjTable.Update）。操作が無いときの案内・理由の一言の期限・リーチ後の自動のツモ切り。</summary>
        public void Tick()
        {
            if (!inited || shownSeat < 0) return;
            float now = Time.time;
            if (reasonMsg.Length > 0 && now > reasonUntil) { reasonMsg = ""; reasonHelp = ""; Refresh(); }
            if (waiting && !promptByIdle && waitKey >= 0 && now - waitStart >= promptIdleSec) { promptByIdle = true; Refresh(); }
            // 時間切れ（同期の NetTable。人が 2 人以上のときだけ）: 残り 10 秒から小さく出す
            if (timerText != null)
            {
                int left = -1;
                if (waiting && table.net != null)
                {
                    float tl = table.net.GetTurnTimeLeft(shownSeat);
                    if (tl >= 0f && tl <= 10f) left = (int)Mathf.Ceil(tl);
                }
                if (left != lastLeft)
                {
                    lastLeft = left;
                    timerText.text = left >= 0 ? MjText.LabelTimeLeft + left + MjText.LabelSec : "";
                }
            }
            if (autoKey >= 0 && waiting && now >= autoAt)
            {
                int key = autoKey;
                autoKey = -1;
                if (key == game.evCount && game.drawnId >= 0 && CanPick(game.drawnId))
                {
                    autoDiscards++;
                    input.Submit(shownSeat, MjGame.A_Discard, game.drawnId);
                }
            }
        }

        Rect CellRect(int id)
        {
            int cell = id < 0 ? 37 : (id == 16 ? 34 : (id == 52 ? 35 : (id == 88 ? 36 : id / 4)));
            // アトラス 2048 四方、セル 256 x 344、8 列。uvRect は左下が原点
            float w = 0.125f, h = 0.16796875f;
            return new Rect((cell % 8) * w, 1f - (cell / 8 + 1) * h, w, h);
        }

        public void Refresh()
        {
            Init();
            int seat = table.localSeat;
            int phase = game.phase;
            bool playing = seat >= 0 && phase != MjGame.P_Idle && phase != MjGame.P_GameEnd;
            if (!playing)
            {
                if (root.activeSelf) root.SetActive(false);
                shownSeat = -1;
                riichiMode = false;
                return;
            }
            if (!root.activeSelf) root.SetActive(true);
            if (shownSeat != seat)
            {
                shownSeat = seat;
                transform.SetPositionAndRotation(anchors[seat].position, anchors[seat].rotation);
            }

            waiting = table.CanSubmit(seat);
            oN = 0;
            if (waiting)
            {
                int n = game.GetOptions(seat);
                for (int i = 0; i < n && oN < 32; i++)
                {
                    oType[oN] = game.optType[i];
                    oArg[oN] = game.optArg[i];
                    oR0[oN] = game.optReason[i * 4];
                    oR1[oN] = game.optReason[i * 4 + 1];
                    oR2[oN] = game.optReason[i * 4 + 2];
                    oR3[oN] = game.optReason[i * 4 + 3];
                    oN++;
                }
            }
            if (!waiting) { riichiMode = false; waitKey = -1; promptByIdle = false; autoKey = -1; }
            tsumoNow = waiting && HasOpt(MjGame.A_Tsumo);
            int len = game.handLen[seat];
            int drawn = (phase == MjGame.P_Turn && game.turnSeat == seat) ? game.drawnId : -1;
            if (waiting && waitKey != game.evCount)
            {
                // 新しい待ち（手番・応答）が始まった
                waitKey = game.evCount;
                waitStart = Time.time;
                promptByIdle = false;
                if ((phase == MjGame.P_Turn || phase == MjGame.P_AfterCall) && game.turnSeat == seat) humanTurns++;
                // リーチ後の上がれないツモ: 1 秒見せてから自動で切る（人の席の操作として、表示側の入力（MjTableInput）から送る）
                autoKey = -1;
                if (phase == MjGame.P_Turn && game.turnSeat == seat && game.riichi[seat] && drawn >= 0 && OnlyTsumogiri(drawn))
                {
                    autoKey = game.evCount;
                    autoAt = Time.time + riichiAutoSec;
                }
            }

            // 手牌（並べ替え。ツモった牌は最後）
            handN = 0;
            for (int i = 0; i < len && handN < HandMax; i++)
            {
                int id = game.hand[seat * 14 + i];
                if (id == drawn) continue;
                int j = handN;
                while (j > 0 && handIds[j - 1] > id) { handIds[j] = handIds[j - 1]; j--; }
                handIds[j] = id;
                handN++;
            }
            if (drawn >= 0 && handN < HandMax) handIds[handN++] = drawn;

            UpdateDoraKinds();
            doraMarks = 0;
            for (int i = 0; i < HandMax; i++)
            {
                GameObject go = handBtn[i].gameObject;
                if (i >= handN) { if (go.activeSelf) go.SetActive(false); continue; }
                if (!go.activeSelf) go.SetActive(true);
                int id = handIds[i];
                handImg[i].uvRect = CellRect(id);
                // ドラの小さな印（説明の文は足さない）
                if (handDora != null && i < handDora.Length && handDora[i] != null)
                {
                    bool dm = IsDora(id);
                    if (dm) doraMarks++;
                    if (handDora[i].gameObject.activeSelf != dm) handDora[i].gameObject.SetActive(dm);
                }
                bool can = waiting && CanPick(id);
                handBtn[i].interactable = can;
                Color fc = can ? (riichiMode ? new Color(1f, 0.55f, 0.1f, 1f) : new Color(1f, 0.92f, 0.3f, 1f)) : new Color(0.25f, 0.25f, 0.25f, 0.6f);
                // ツモで上がれるときは、ツモ牌の縁を弱めてツモのボタンを目立たせる
                if (can && tsumoNow && id == drawn) fc = new Color(0.55f, 0.52f, 0.35f, 0.7f);
                handFrame[i].color = fc;
            }
            PlaceMelds(seat, drawn >= 0);
            RefreshWait(seat, drawn);
            BuildActions();
        }

        // 自分の副露を、手牌の列の右に小さく並べる（鳴いた牌は橙）。手牌のボタンは x = -480 + i*72（ツモった牌は +12）
        void PlaceMelds(int seat, bool hasDrawn)
        {
            float x = -480f + handN * 72f + (hasDrawn ? 12f : 0f) - 36f + 34f; // 最後の手牌の右端 + 隙間
            int k = 0;
            int mc = game.meldCount[seat];
            for (int m = 0; m < mc; m++)
            {
                int called = game.meldCalledId[seat * 4 + m];
                for (int j = 0; j < 4; j++)
                {
                    int id = game.meldIds[seat * 16 + m * 4 + j];
                    if (id < 0 || k >= meldImg.Length) continue;
                    RawImage img = meldImg[k];
                    if (!img.gameObject.activeSelf) img.gameObject.SetActive(true);
                    img.uvRect = CellRect(id);
                    meldRt[k].anchoredPosition = new Vector2(x + 23f, 134f);
                    // 鳴いた牌だけ、橙の枠で示す（牌の面は塗らない。暗槓には無い）
                    bool mark = called >= 0 && id == called;
                    if (meldFrame[k].gameObject.activeSelf != mark) meldFrame[k].gameObject.SetActive(mark);
                    if (mark) ((RectTransform)meldFrame[k].transform).anchoredPosition = new Vector2(x + 23f, 134f);
                    x += 48f;
                    k++;
                }
                x += 10f;
            }
            for (; k < meldImg.Length; k++)
            {
                if (meldImg[k].gameObject.activeSelf) meldImg[k].gameObject.SetActive(false);
                if (meldFrame[k].gameObject.activeSelf) meldFrame[k].gameObject.SetActive(false);
            }
        }

        // チーの候補の名前。色が分かるように「三・四・五 萬」「3・4・5 筒」「3・4・5 索」
        string ChiNames(int startKind)
        {
            int n = startKind % 9;
            if (startKind >= 27 || n > 6) return "";
            int suit = startKind / 9;
            if (suit == 0)
            {
                string nums = "一二三四五六七八九";
                return nums.Substring(n, 1) + "・" + nums.Substring(n + 1, 1) + "・" + nums.Substring(n + 2, 1) + " 萬";
            }
            return (n + 1) + "・" + (n + 2) + "・" + (n + 3) + (suit == 1 ? " 筒" : " 索");
        }

        bool HasOpt(int t)
        {
            for (int i = 0; i < oN; i++) if (oType[i] == t) return true;
            return false;
        }

        bool CanPick(int id)
        {
            int want = riichiMode ? MjGame.A_Riichi : MjGame.A_Discard;
            for (int i = 0; i < oN; i++) if (oType[i] == want && oArg[i] == id) return true;
            return false;
        }

        bool OnlyTsumogiri(int drawn)
        {
            for (int i = 0; i < oN; i++)
            {
                int t = oType[i];
                if (t == MjGame.A_Discard && oArg[i] == drawn) continue;
                return false; // ツモ・カン・ほかの牌が選べるなら自動にしない
            }
            return true;
        }

        void BuildActions()
        {
            int nb = 0;
            string help = "";
            bool hasRiichi = false;
            bool hasDiscard = false;
            bool menzen = shownSeat >= 0 && game.IsMenzen(shownSeat);
            lastNoYakuMark = false;
            curMenzen = menzen;
            chiN = 0;
            for (int i = 0; i < oN; i++)
            {
                if (oType[i] == MjGame.A_Discard) hasDiscard = true;
                if (oType[i] == MjGame.A_Riichi) hasRiichi = true;
                if (oType[i] == MjGame.A_Chi) chiN++;
            }
            if (riichiMode)
            {
                SetAct(nb, A_Cancel, 0, -1, -1, -1, -1); nb++;
            }
            else
            {
                if (hasRiichi)
                {
                    // リーチは 1 つのボタンにまとめる（押したら宣言牌を選ぶ）
                    SetAct(nb, MjGame.A_Riichi, 0, -1, -1, -1, -1); nb++;
                    // リーチの一言はメインのメッセージに出す（説明の行だけだと目立たないため）
                }
                // チーの候補: ボタンは右から並ぶので、大きい順に入れて「左から数の小さい順」に見せる
                for (int a = 1; a < oN; a++)
                {
                    int b = a;
                    while (b > 0 && oType[b] == MjGame.A_Chi && oType[b - 1] == MjGame.A_Chi && oArg[b - 1] < oArg[b])
                    {
                        int t0 = oArg[b]; oArg[b] = oArg[b - 1]; oArg[b - 1] = t0;
                        t0 = oR0[b]; oR0[b] = oR0[b - 1]; oR0[b - 1] = t0;
                        t0 = oR1[b]; oR1[b] = oR1[b - 1]; oR1[b - 1] = t0;
                        t0 = oR2[b]; oR2[b] = oR2[b - 1]; oR2[b - 1] = t0;
                        t0 = oR3[b]; oR3[b] = oR3[b - 1]; oR3[b - 1] = t0;
                        b--;
                    }
                }
                int key = game.evCount;
                for (int i = 0; i < oN; i++)
                {
                    int t = oType[i];
                    if (t == MjGame.A_Discard || t == MjGame.A_Riichi) continue;
                    if (nb >= ActMax) break;
                    SetAct(nb, t, oArg[i], oR0[i], oR1[i], oR2[i], oR3[i]);
                    string h = "";
                    // ポン・チー・カンの説明は半荘で最初の 1 回だけ（その場面の間は出し続ける）。2 回目からは出さない。
                    // 門前を崩すことは、ボタンのサブラベル「リーチ不可」で示す
                    if (t == MjGame.A_Pon)
                    {
                        if (ponHelpKey < 0) ponHelpKey = key;
                        h = ponHelpKey == key ? (menzen ? MjText.HelpPonFirst : MjText.HelpPonFirstOpen) : "";
                    }
                    else if (t == MjGame.A_Chi)
                    {
                        if (chiHelpKey < 0) chiHelpKey = key;
                        h = chiHelpKey == key ? (menzen ? MjText.HelpChiFirst : MjText.HelpChiFirstOpen) : "";
                    }
                    else if (t == MjGame.A_Minkan || t == MjGame.A_Ankan || t == MjGame.A_Kakan)
                    {
                        if (kanHelpKey < 0) kanHelpKey = key;
                        h = kanHelpKey == key ? ((t == MjGame.A_Minkan && menzen) ? MjText.HelpKanFirstOpen : MjText.HelpKanFirst) : "";
                    }
                    else if (t == MjGame.A_Kyuushu) h = MjText.HelpKyuushu;
                    if (h.Length > 0 && help.IndexOf(h) < 0) help = help + h + "\n";
                    nb++;
                }
                // ドラの印が半荘で初めて出た手番だけ、意味を 1 行
                if (waiting && doraMarks > 0)
                {
                    if (doraHelpKey < 0) doraHelpKey = key;
                    if (doraHelpKey == key) help = help + MjText.HelpDora + "\n";
                }
                // 「役なし注意」が半荘で初めて出た場面だけ、短い説明を 1 行添える
                if (lastNoYakuMark)
                {
                    if (noYakuHelpKey < 0) noYakuHelpKey = key;
                    if (noYakuHelpKey == key) help = help + MjText.HelpNoYaku + "\n";
                }
            }
            for (int k = nb; k < ActMax; k++)
            {
                GameObject go = actBtn[k].gameObject;
                if (go.activeSelf) go.SetActive(false);
            }

            // メインのメッセージは 1 行（上がり ＞ リーチの宣言牌 ＞ 上がれない理由 ＞ 応答 ＞ 最初の数手番・操作が無いときの打牌の案内）
            string info = "";
            int tr = (waiting && hint != null) ? hint.TsumoReason(shownSeat, HasOpt(MjGame.A_Tsumo)) : MjHint.R_None;
            // 鳴いた直後の打牌は、何をするかが変わる場面なので毎回出す
            bool prompt = humanTurns <= promptFirstTurns || promptByIdle || game.phase == MjGame.P_AfterCall;
            if (waiting && (HasOpt(MjGame.A_Tsumo) || HasOpt(MjGame.A_Ron))) info = MjText.InfoWin;
            else if (waiting && riichiMode) info = MjText.InfoRiichiPick;
            else if (tr == MjHint.R_NoYaku)
            {
                info = MjText.ReasonNoYaku;
                // 役なしの理由を半荘で初めて出す場面だけ、1 行の補足（その場面の間は出し続ける）
                if (tsumoReasonKey != game.evCount) { tsumoReasonKey = game.evCount; tsumoReasonHelp = NoYakuHintOnce(shownSeat); }
                if (tsumoReasonHelp.Length > 0) help = help + tsumoReasonHelp + "\n";
            }
            else if (waiting && hasRiichi) info = MjText.HelpRiichi;
            else if (waiting && game.phase == MjGame.P_Respond)
            {
                // 鳴くかどうかを選ぶ場面は「もらう？」をメインのメッセージにする。上がれない理由（ロン）は補足の行へ
                // 「いらなければパス」は半荘で最初の 1 回の場面だけ。2 回目からは「もらう？」だけ
                if (respKey < 0) respKey = game.evCount;
                info = respKey == game.evCount ? MjText.InfoRespond : MjText.InfoRespondShort;
                if (reasonMsg.Length > 0) help = reasonMsg + "\n" + help;
            }
            else if (reasonMsg.Length > 0) info = reasonMsg;
            else if (waiting && hasDiscard && (HasOpt(MjGame.A_Ankan) || HasOpt(MjGame.A_Kakan)) && kanHelpKey == game.evCount) info = MjText.InfoKanTurn;
            else if (waiting && hasDiscard && autoKey < 0 && prompt) info = MjText.InfoDiscard;
            infoText.text = info;
            lastInfo = info;
            // 上がれない理由（ロン）は自分の番でない時に出るので、その補足は待っていなくても出す
            helpText.text = waiting ? help : (reasonMsg.Length > 0 ? reasonHelp : "");
        }

        [System.NonSerialized] int doraHelpKey = -1;
        [System.NonSerialized] bool curMenzen;
        [System.NonSerialized] int chiN;
        [System.NonSerialized] int tsumoReasonKey = -1;
        [System.NonSerialized] string tsumoReasonHelp = "";

        /// <summary>リーチの宣言牌にできる牌の種類のうち、切るとフリテン（待ちのどれかが自分の河にある。切る牌そのものを含む）になる種類の数。all に種類の数</summary>
        [System.NonSerialized] int riichiKindsAll; // RiichiFuritenKinds が数えた、宣言牌にできる種類の数
        int RiichiFuritenKinds()
        {
            int all = 0;
            riichiKindsAll = 0;
            int fr = 0;
            if (hint == null || shownSeat < 0) return 0;
            bool[] seen = new bool[34];
            for (int i = 0; i < oN; i++)
            {
                if (oType[i] != MjGame.A_Riichi) continue;
                int id = oArg[i];
                if (id < 0 || seen[id / 4]) continue;
                seen[id / 4] = true;
                all++;
                int n = hint.Waits(shownSeat, id);
                bool f = n > 0 && hint.WaitsInOwnRiver(shownSeat, n);
                for (int j = 0; j < n && !f; j++) if (hint.waitKinds[j] == id / 4) f = true;
                if (f) fr++;
            }
            riichiKindsAll = all;
            return fr;
        }

        void SetAct(int k, int type, int arg, int r0, int r1, int r2, int r3)
        {
            bType[k] = type;
            bArg[k] = arg;
            GameObject go = actBtn[k].gameObject;
            if (!go.activeSelf) go.SetActive(true);
            actBtn[k].interactable = true;
            actLabel[k].text = LabelOf(type);
            bool win = type == MjGame.A_Ron || type == MjGame.A_Tsumo;
            // ロン・ツモは赤く大きく（メインのメッセージ「上がれます！」と合わせて、押す所がすぐ分かるように）
            if (actBg != null && k < actBg.Length && actBg[k] != null) actBg[k].color = win ? new Color(0.95f, 0.38f, 0.33f, 1f) : new Color(1f, 0.76f, 0.28f, 1f); // サンゴと琥珀（JtSceneBuild.UiAccent2・UiAccent）
            // 大きくした分が上の手牌の枠にかからないように、少し下げる（上の端は元と同じ 92）
            // 大きくしすぎるとはみ出して見えるので、大きさは控えめ（5%）にして、色で目立たせる
            go.transform.localScale = win ? new Vector3(1.05f, 1.05f, 1f) : Vector3.one;
            ((RectTransform)go.transform).anchoredPosition = new Vector2(470f - k * 134f, win ? 37f : 40f);
            actLabel[k].color = win ? Color.white : Color.black;
            // 鳴くと役が無くなりそうなら「役なし注意」（ローカルのプレイヤーの手の近似）
            bool warn = false;
            bool callOpen = type == MjGame.A_Pon || type == MjGame.A_Chi || type == MjGame.A_Minkan;
            if (callOpen && hint != null)
                warn = hint.CallLosesYaku(shownSeat, type, game.respTileId / 4, arg, r0, r1, r2);
            if (warn) lastNoYakuMark = true;
            // サブラベルは 2 行（役なし注意・形の名前・リーチ不可のどれも消えないように）
            //   1 行目: 役なし注意（赤）か、リーチ不可（茶）。役なし注意のときはリーチ不可を出さない（鳴けば役が無いので、リーチの話より先）
            //   2 行目: チーの候補が複数なら、どの 3 枚か（ボタンの牌の画像もある）
            string first = "";
            if (warn) first = "<color=#BF0D0D>" + MjText.BtnSubNoYaku + "</color>";
            else if (type == MjGame.A_Kyuushu) first = MjText.BtnSubKyuushu;
            else if (callOpen && curMenzen) first = "<color=#733300>" + MjText.BtnSubNoRiichi + "</color>";
            else if (type == MjGame.A_Riichi)
            {
                // フリテンの注意だけ（どの牌でそうなるかは出さない）。リーチは押せるまま
                int fr = RiichiFuritenKinds();
                if (fr > 0) first = "<color=#BF0D0D>" + (fr == riichiKindsAll ? MjText.BtnSubRiichiFuriten : MjText.BtnSubRiichiFuritenSome) + "</color>";
            }
            string second = (type == MjGame.A_Chi && chiN >= 2) ? ChiNames(arg) : "";
            actSub[k].color = new Color(0.2f, 0.1f, 0f, 1f);
            bool two = first.Length > 0 && second.Length > 0;
            actSub[k].fontSize = two ? 13 : 15;
            actSub[k].text = two ? first + "\n" + second : (first.Length > 0 ? first : second);
            // 使う牌の絵（手から使う牌＋鳴く牌）
            int called = -1;
            if (type == MjGame.A_Pon || type == MjGame.A_Chi || type == MjGame.A_Minkan || type == MjGame.A_Ron) called = game.respTileId;
            if (type == MjGame.A_Tsumo) called = game.drawnId;
            int n = 0;
            int[] ids = new int[4];
            if (r0 >= 0) ids[n++] = r0;
            if (r1 >= 0) ids[n++] = r1;
            if (r2 >= 0) ids[n++] = r2;
            if (r3 >= 0 && n < 4) ids[n++] = r3;   // 暗槓は 4 枚
            if (called >= 0 && n < 4) ids[n++] = called;
            if (type == MjGame.A_Ankan || type == MjGame.A_Kakan)
            {
                // ボタンの牌の画像は同じ牌 4 枚（4 枚をまとめる、が分かるように）。引数は kind
                n = 4;
                for (int j = 0; j < 4; j++) ids[j] = arg * 4 + 1;
            }
            if (type == MjGame.A_Pass || type == A_Cancel || type == MjGame.A_Riichi || type == MjGame.A_Kyuushu) n = 0;
            // 数の順に並べ、鳴く牌・和了牌は色を付けて目立たせる
            for (int a = 1; a < n; a++)
            {
                int v = ids[a]; int c = a;
                while (c > 0 && ids[c - 1] > v) { ids[c] = ids[c - 1]; c--; }
                ids[c] = v;
            }
            for (int j = 0; j < 4; j++)
            {
                RawImage img = actImg[k * 4 + j];
                Image fr = actFrame[k * 4 + j];
                bool on = j < n;
                if (img.gameObject.activeSelf != on) img.gameObject.SetActive(on);
                // 鳴く牌（ポン・チー・明槓）だけ橙の枠。ロン・ツモ・暗槓・加槓には付けない
                bool mark = on && called >= 0 && ids[j] == called && (type == MjGame.A_Pon || type == MjGame.A_Chi || type == MjGame.A_Minkan);
                if (fr.gameObject.activeSelf != mark) fr.gameObject.SetActive(mark);
                if (actDora != null && k * 4 + j < actDora.Length && actDora[k * 4 + j] != null)
                {
                    // 暗槓・加槓のボタンの牌の画像は kind から作った id なので、赤 5 の印は付けない（ドラの kind だけ見る）
                    bool dm = on && (type == MjGame.A_Ankan || type == MjGame.A_Kakan ? doraKind[ids[j] / 4] : IsDora(ids[j]));
                    Image di = actDora[k * 4 + j];
                    if (di.gameObject.activeSelf != dm) di.gameObject.SetActive(dm);
                    if (dm) ((RectTransform)di.transform).anchoredPosition = new Vector2((j - (n - 1) * 0.5f) * 30f + 13f, -28f + 18f);
                }
                if (on)
                {
                    img.uvRect = CellRect(ids[j]);
                    img.color = Color.white;
                    Vector2 p = new Vector2((j - (n - 1) * 0.5f) * 30f, -28f); // 枚数に合わせて中央に
                    actImgRt[k * 4 + j].anchoredPosition = p;
                    if (mark) ((RectTransform)fr.transform).anchoredPosition = p;
                }
            }
        }

        string LabelOf(int t)
        {
            if (t == MjGame.A_Pon) return MjText.BtnPon;
            if (t == MjGame.A_Chi) return MjText.BtnChi;
            if (t == MjGame.A_Minkan || t == MjGame.A_Ankan || t == MjGame.A_Kakan) return MjText.BtnKan;
            if (t == MjGame.A_Ron) return MjText.BtnRon;
            if (t == MjGame.A_Tsumo) return MjText.BtnTsumo;
            if (t == MjGame.A_Riichi) return MjText.BtnRiichi;
            if (t == MjGame.A_Kyuushu) return MjText.BtnKyuushu;
            if (t == MjGame.A_Pass) return MjText.BtnPass;
            if (t == A_Cancel) return MjText.BtnCancel;
            return "?";
        }

        void PressHand(int i)
        {
            if (!waiting || i >= handN || shownSeat < 0) return;
            int id = handIds[i];
            if (!CanPick(id)) return;
            int type = riichiMode ? MjGame.A_Riichi : MjGame.A_Discard;
            riichiMode = false;
            input.Submit(shownSeat, type, id);
        }

        void PressAct(int k)
        {
            if (!waiting || shownSeat < 0) return;
            int t = bType[k];
            if (t == MjGame.A_Riichi) { riichiMode = true; Refresh(); return; }
            if (t == A_Cancel) { riichiMode = false; Refresh(); return; }
            riichiMode = false;
            input.Submit(shownSeat, t, bArg[k]);
        }

        public void H0() { PressHand(0); }
        public void H1() { PressHand(1); }
        public void H2() { PressHand(2); }
        public void H3() { PressHand(3); }
        public void H4() { PressHand(4); }
        public void H5() { PressHand(5); }
        public void H6() { PressHand(6); }
        public void H7() { PressHand(7); }
        public void H8() { PressHand(8); }
        public void H9() { PressHand(9); }
        public void H10() { PressHand(10); }
        public void H11() { PressHand(11); }
        public void H12() { PressHand(12); }
        public void H13() { PressHand(13); }
        public void A0() { PressAct(0); }
        public void A1() { PressAct(1); }
        public void A2() { PressAct(2); }
        public void A3() { PressAct(3); }
        public void A4() { PressAct(4); }
        public void A5() { PressAct(5); }
        public void A6() { PressAct(6); }
        public void A7() { PressAct(7); }
    }
}
