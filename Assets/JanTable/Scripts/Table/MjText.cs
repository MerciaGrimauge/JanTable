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

namespace JanTable
{
    /// <summary>
    /// 卓の表示とパネルの文言を 1 か所にまとめた物（日本語。フォントは Noto Sans JP）。
    /// 文言を変えるときはここだけを直す。役の表示名は yakuName（ふだんの呼び名）で、MjYaku.GetYakuName は使わない。
    /// 方針: 毎巡の手順の文は出さない。その場面で本当に要る一言と、
    /// 起きた後に知りたいこと（上がれない理由・役）だけを出す。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjText : UdonSharpBehaviour
    {
        // 操作のボタン
        public const string BtnPon = "ポン";
        public const string BtnChi = "チー";
        public const string BtnKan = "カン";
        public const string BtnRon = "ロン";
        public const string BtnTsumo = "ツモ";
        public const string BtnRiichi = "リーチ";
        public const string BtnKyuushu = "流す";              // ボタンの幅に収まるように短く。サブラベルに「九種九牌」
        public const string BtnSubKyuushu = "九種九牌";
        public const string BtnPass = "パス";
        public const string BtnCancel = "やめる";
        public const string BtnStart = "始める";
        public const string BtnNext = "次の局へ";
        public const string BtnSubNoYaku = "役なし注意";   // 鳴くと役が無くなりそうなとき（近似）

        // パネルの案内（メインのメッセージは 1 行だけ）
        public const string InfoDiscard = "捨てる牌を 1 枚押してください"; // 半荘の最初の 3 手番か、5 秒操作が無いときだけ
        public const string InfoWin = "上がれます！";
        public const string InfoRiichiPick = "光っている牌から 1 枚選んで捨てます";
        public const string InfoRespond = "もらう？ いらなければパス"; // 半荘で最初の 1 回
        public const string InfoRespondShort = "もらう？";              // 2 回目から
        public const string InfoKanTurn = "カンする？ しないなら牌を捨てる"; // 自分の番のカン（半荘で最初の 1 回の場面だけ）
        public const string BtnSubRiichiFuriten = "フリテン: ロン不可";       // リーチのサブラベル: どの牌を切ってもフリテン
        public const string BtnSubRiichiFuritenSome = "切り方でフリテン";     // 切る牌によってはフリテン（どの牌かは出さない）
        public const string BtnSubNoRiichi = "リーチ不可";              // 門前を崩す鳴きのボタンのサブラベル（役なし注意を優先）

        // 操作の説明（ポン・チー・カンの長い説明は半荘で最初の 1 回だけ）。
        // 文の調子は「〜にする（〜）」の形にそろえる。長い方も、短い方に「何を使うか」を足しただけにする
        public const string HelpPonFirst = "ポン: 手の 2 枚とこの牌で、同じ牌 3 枚にする（リーチ不可）";
        public const string HelpPonFirstOpen = "ポン: 手の 2 枚とこの牌で、同じ牌 3 枚にする";
        public const string HelpChiFirst = "チー: 左の人のこの牌で、続き番号 3 枚にする（リーチ不可）";
        public const string HelpChiFirstOpen = "チー: 左の人のこの牌で、続き番号 3 枚にする";
        public const string HelpPon = "ポン: 同じ牌 3 枚にする（リーチ不可）";
        public const string HelpPonOpen = "ポン: 同じ牌 3 枚にする";
        public const string HelpChi = "チー: 続き番号 3 枚にする（リーチ不可）";
        public const string HelpChiOpen = "チー: 続き番号 3 枚にする";
        public const string HelpKanFirst = "カン: 同じ牌 4 枚にする";
        public const string HelpKanFirstOpen = "カン: 同じ牌 4 枚にする（リーチ不可）"; // 明槓で門前を崩すときだけ
        public const string HelpRiichi = "リーチ: あと 1 枚で上がり（1000 点を出して宣言）"; // 「1000 点」だけだと、もらえる点と読まれるため「出して」と書く
        public const string HelpKyuushu = "九種九牌: 端と字の牌が 9 種類以上（この局を流せる）";
        public const string HelpNoYaku = "役なし注意: もらうと、上がるのに要る「役」が無くなりそう";

        // 上がれない理由（形はできているのにボタンが出ないとき、その場面だけ）
        public const string ReasonNoYaku = "役が無いので上がれません（牌を捨てて続けます）";
        public const string ReasonNoYakuRon = "役が無いので、この牌では上がれません";
        // 役なしの理由を半荘で初めて出すときだけ添える 1 行（鳴いた手）。門前の手は「リーチすれば」の方
        // 鳴いた後に「鳴かなければ」と言っても遅いので、今の手の事実だけを言う
        public const string ReasonNoYakuHintOpen = "鳴いた手はリーチできないので、役のある形が要ります";
        public const string ReasonNoYakuHintClosed = "リーチすれば役が付きます";
        public const string ReasonFuriten = "待ちの牌を前に自分で捨てているので上がれません（フリテン）";
        public const string ReasonMissed = "待ちの牌を見逃した後なので上がれません（フリテン）";
        // 卓のモード（インスタンスのオーナーが決める）
        public const string ModeNormal = "ふつうの卓";
        public const string ModeBeginner = "初心者卓（トビ無し・ヒント多め）";
        public const string ModePre = "卓のモード: ";
        public const string ModeWho = "モードを決める人: ";
        public const string ModeWhoWait = "確認中…";
        public const string BtnModeBeginner = "初心者卓にする";
        public const string BtnModeNormal = "ふつうの卓にする";
        // 局の数（0 半荘・1 東風戦・2 一荘戦。局の数は連荘が無いときの数）
        // 初めての人には「東風戦」などが通じないので、数を先に書く
        public const string LenHanchan = "長さ: 8 局（半荘）";
        public const string LenTonpu = "長さ: 4 局（東風戦）";
        public const string LenIichan = "長さ: 16 局（一荘戦）";
        public const string BtnLenTonpu = "短くする（4 局）";
        public const string BtnLenIichan = "長くする（16 局）";
        public const string BtnLenHanchan = "ふつうにする（8 局）";
        public string LengthName(int len) { return len == 1 ? LenTonpu : (len == 2 ? LenIichan : LenHanchan); }
        /// <summary>局の数のボタンの文字（押すと次の長さになる）。</summary>
        public string LengthButton(int len) { return len == 0 ? BtnLenTonpu : (len == 1 ? BtnLenIichan : BtnLenHanchan); }
        // 頭ハネ
        public const string ResAtamahanePost = " のロンは、先の人が上がったので無し（頭ハネ）";
        public const string ReasonChiLostPon = "先にポンした人がいたので、チーは無しになりました（ポン・カンはチーより先です）";
        public const string ReasonChiLostRon = "先にロンした人がいたので、チーは無しになりました";
        public const string ReasonAtamahane = "先にロンした人がいたので、あなたのロンは無しになりました（頭ハネ: 捨てた人の次の人から順に 1 人だけが上がれます）";

        // ガイドブック（各自の手元に出す本。同期しない）
        public const string BtnGuide = "ガイド";
        public const string BtnGuideBook = "ガイドブック";
        public const string BtnGuidePrev = "◀ 前";
        public const string BtnGuideNext = "次 ▶";
        public const string BtnGuideClose = "閉じる";

        // 表示
        public const string LabelYou = "あなた";
        /// <summary>人の席だが、その人がもうインスタンスに居ない（抜けた席になるまでの間・終局の後）</summary>
        public const string LabelGone = "抜けた人";
        /// <summary>対局中の抜けた席（人が居ない。卓の Owner（NetTable の Owner）が既定の操作で進める）</summary>
        public const string LabelAbsent = "（空席・自動）";
        /// <summary>対局の前に、だれも座っていない席</summary>
        public const string LabelEmpty = "空席";
        public const string LabelHonba = "本場";
        public const string LabelDoraIs = "ドラ: "; // スコアバーの実際のドラ
        public const string CutinTsumo = "ツモ！";   // 上がりのカットイン
        public const string CutinRon = "ロン！";
        public const string LabelKyotaku = "場のリーチ棒"; // 「供託」は初心者に通じないため
        public const string LabelLeft = "残り";
        public const string LabelKyoku = "局";
        public const string LabelHan = "翻";
        public const string LabelPoint = "点";
        public const string LabelDealer = "親";
        public const string LabelDora = "ドラ表示";   // 卓のドラ表示牌のラベル（DoraLabel。ドラそのものは手牌とボタンの牌の印で示す）
        public const string LabelWaitPre = "待ち: ";
        public const string LabelWaitNoYaku = "（役が無いので、このままでは上がれません）"; // 待ちの全部で役が無いとき
        // 待ちの牌を自分で捨てているとき（リーチしてから、ロンできなかった後に初めて分かるため）
        public const string LabelWaitFuriten = "（待ちの牌を自分で捨てているので、ロンはできません。ツモなら上がれます）";
        public const string HelpDora = "赤い点: ドラ（上がると点が増える牌）";            // 初めて印が出た手番だけ
        // 開始前（と終局の後）のパネル
        public const string LabelIdle = "椅子に座って「始める」\n（4 人そろうと始められます）";
        public const string LabelTitle = "はじめての麻雀卓";
        public const string LabelSeatedPre = "座っている人: ";
        public const string LabelSeatedPost = " 人";
        public const string LabelNeedPre = "あと ";
        public const string LabelNeedPost = " 人座ると始められます";
        public const string LabelTimeLeft = "あと ";
        public const string LabelSec = " 秒";

        // 結果
        public const string ResRon = "ロン";
        public const string ResTsumo = "ツモ";
        public const string ResFromPre = "（";
        public const string ResFromPost = "から）";
        public const string ResDraw = "流局";
        public const string ResTenpai = "テンパイ（あと 1 枚）";
        public const string ResNoTenpai = "全員ノーテン";
        public const string ResDrawNote = "（テンパイでない人が、テンパイの人に点を払います）";
        public const string ResGameEnd = "対局終了";
        public const string ResFinalSoon = "（このあと、最終の順位）"; // 最後の局の結果を出している間の一言
        public const string ResRank = "位";
        public const string ResYourRankPre = "あなたは ";
        public const string ResYourRankPost = " 位でした";
        public const string ResNextIn = "次の局まで ";
        public const string ResMove = "【点の移動】";
        public const string ResHanNote = "（翻: 役の点の数え方。多いほど高い）";
        public const string ResKyotakuWord = "場のリーチ棒 +"; // 上がりの点の内訳
        public const string ResHonbaWord = "本場 +";
        // 本場・場のリーチ棒で点が動いた最初の局だけ添える（意味をここで伝える）
        public const string ResKyotakuNote = "（場のリーチ棒: 前にリーチで出た 1000 点。上がった人がもらいます）";
        public const string ResHonbaNote = "（本場: 親が続いた・流局した数。1 本場ごとに上がりが 300 点増えます）";
        // 対局中に立った人へ（中央のパネル）
        public const string StandGracePre = "席に戻ると続けられます（あと ";
        public const string StandGracePost = " 秒）";
        // 自風・場風（スコアバーの下の行。自風と場風が分かるように）
        public const string WindMinePre = "あなたの風 ";
        public const string WindFieldPre = "　場の風 ";
        public const string WindNote = "　（この 2 つと 白・發・中 は、3 枚そろえると役）";
        public const string WindNoteSamePre = "　（";
        public const string WindNoteSamePost = " は 3 枚で 2 翻。白・發・中 も 3 枚で役）";
        public const string ResNagashi = "流し満貫（捨てた牌が全部 1・9・字の牌）";
        public const string ResPaoPost = " が責任払いになりました";
        public const string ResPaoHelp = "（役満の決め手を鳴かせたので、その分を払います）";
        public const string LabelLegend = "▶ 番の人　● リーチ中";
        public const string ResKyuushuNote = "（配り直し。親はそのまま）";
        public const string RelSelf = "あなた";
        public const string RelRight = "右";
        public const string RelFront = "向かい";
        public const string RelLeft = "左";

        // 途中流局（MjGame.E_Abort の a）
        public const string AbortKyuushu = "九種九牌で流局";
        public const string AbortSuufon = "四風連打で流局（1 巡目に 4 人が同じ風の牌）";
        public const string AbortSuuchaRiichi = "四家立直で流局（4 人ともリーチ）";
        public const string AbortSuukaikan = "四開槓で流局（カンが 4 回）";

        [System.NonSerialized] public string[] windName;    // 東南西北
        [System.NonSerialized] public string[] levelName;   // MjYaku.L_*
        [System.NonSerialized] public string[] kindName;    // 34 種
        [System.NonSerialized] public string[] endName;     // MjGame.End_*
        [System.NonSerialized] public string[] yakuNote;    // MjYaku.Y_* ごとの一言（結果のパネルだけ）
        [System.NonSerialized] public string[] yakuName;    // MjYaku.Y_* ごとの表示名（ふだんの呼び名。役満は漢字に読み仮名）
        [System.NonSerialized] bool inited;

        public void Init()
        {
            if (inited) return;
            inited = true;
            windName = new string[] { "東", "南", "西", "北" };
            // 役の表示名（MjYaku.Y_* の順）
            yakuName = new string[] {
                "リーチ", "一発", "ツモ", "タンヤオ", "ピンフ", "イーペーコー",
                "役牌（自風）", "役牌（場風）", "役牌（白）", "役牌（發）", "役牌（中）",
                "リンシャン", "チャンカン", "ハイテイ", "ホウテイ", "ダブルリーチ",
                "サンショク", "イッツー", "チャンタ", "チートイツ", "トイトイ", "サンアンコー",
                "サンショクドウコー", "サンカンツ", "ショウサンゲン", "ホンロウトウ", "リャンペーコー", "ジュンチャン",
                "ホンイツ", "チンイツ",
                "天和（テンホー）", "地和（チーホー）", "国士無双（コクシムソウ）", "四暗刻（スーアンコー）", "大三元（ダイサンゲン）",
                "字一色（ツーイーソー）", "緑一色（リューイーソー）", "清老頭（チンロートー）", "小四喜（ショウスーシー）", "大四喜（ダイスーシー）",
                "四槓子（スーカンツ）", "九蓮宝燈（チューレンポートー）",
                "ドラ", "赤ドラ", "裏ドラ" };
            levelName = new string[] { "", "満貫", "跳満", "倍満", "三倍満", "役満" };
            // ふつうの終わり（南 4 局）は「対局終了」と重なるので書かない。途中で終わったときだけ理由を書く
            endName = new string[] { "", "持ち点が 0 より下の人が出ました", "最後の局の親が 1 位で終わりました", "座っている人が居なくなったので、打ち切りました" };
            kindName = new string[34];
            string[] num = { "一", "二", "三", "四", "五", "六", "七", "八", "九" };
            for (int i = 0; i < 9; i++)
            {
                kindName[i] = num[i] + "萬";
                kindName[9 + i] = (i + 1) + "筒";
                kindName[18 + i] = (i + 1) + "索";
            }
            kindName[27] = "東"; kindName[28] = "南"; kindName[29] = "西"; kindName[30] = "北";
            kindName[31] = "白"; kindName[32] = "發"; kindName[33] = "中";

            yakuNote = new string[MjYaku.YakuKinds];
            for (int i = 0; i < yakuNote.Length; i++) yakuNote[i] = "";
            yakuNote[0] = "鳴かずにテンパイして宣言";
            yakuNote[1] = "リーチから 1 巡のうちに上がり";
            yakuNote[2] = "鳴かずに自分で引いて上がり";
            yakuNote[3] = "2〜8 の牌だけ";
            yakuNote[4] = "鳴かずに、順番の組だけで待ちが両側";
            yakuNote[5] = "鳴かずに、同じ順番の組が 2 つ";
            yakuNote[6] = "自分の風の牌を 3 枚";
            yakuNote[7] = "場の風の牌を 3 枚";
            yakuNote[8] = "白を 3 枚";
            yakuNote[9] = "發を 3 枚";
            yakuNote[10] = "中を 3 枚";
            yakuNote[11] = "カンの後に引いた牌で上がり";
            yakuNote[12] = "人がカンで足した牌で上がり";
            yakuNote[13] = "最後の牌を引いて上がり";
            yakuNote[14] = "最後に捨てられた牌で上がり";
            yakuNote[15] = "最初の捨て牌でリーチ";
            yakuNote[16] = "3 色で同じ数の順番の組";
            yakuNote[17] = "1 色で 1〜9 がそろう";
            yakuNote[18] = "どの組にも 1・9・字の牌";
            yakuNote[19] = "同じ牌 2 枚の組が 7 つ";
            yakuNote[20] = "同じ牌 3 枚の組だけ";
            yakuNote[21] = "鳴かずに集めた 3 枚の組が 3 つ";
            yakuNote[22] = "3 色で同じ数の 3 枚の組";
            yakuNote[23] = "カンが 3 つ";
            yakuNote[24] = "白・發・中のうち 2 組と 1 対";
            yakuNote[25] = "1・9・字の牌だけ";
            yakuNote[26] = "同じ順番の組が 2 つずつ";
            yakuNote[27] = "どの組にも 1・9（字の牌なし）";
            yakuNote[28] = "1 色と字の牌だけ";
            yakuNote[29] = "1 色だけ";
            yakuNote[30] = "親が配られた牌で上がり";
            yakuNote[31] = "最初に引いた牌で上がり";
            yakuNote[32] = "1・9・字の牌が全種類";
            yakuNote[33] = "鳴かずに集めた 3 枚の組が 4 つ";
            yakuNote[34] = "白・發・中を 3 枚ずつ";
            yakuNote[35] = "字の牌だけ";
            yakuNote[36] = "緑の牌だけ";
            yakuNote[37] = "1 と 9 だけ";
            yakuNote[38] = "風の牌 3 組と 1 対";
            yakuNote[39] = "風の牌を 4 組";
            yakuNote[40] = "カンが 4 つ";
            yakuNote[41] = "1 色の 1112345678999 の形";
            yakuNote[42] = "ドラ 1 枚ごとに 1 翻";
            yakuNote[43] = "赤い 5 は 1 枚ごとに 1 翻";
            yakuNote[44] = "リーチで上がると裏の牌もドラ";
        }

        public string YakuNote(int id)
        {
            if (id < 0 || id >= yakuNote.Length) return "";
            return yakuNote[id];
        }

        // ---- ガイドブックのページ（MjGuide が開く前に BuildGuide を呼ぶ）。説明しすぎない短さ ----
        [System.NonSerialized] public string[] guideTitle;
        [System.NonSerialized] public string[] guideBody;

        string YakuLine(int id, string han)
        {
            return "<b>" + yakuName[id] + "</b>　" + han + "\n<color=#AEB4BE>　" + yakuNote[id] + "</color>\n";
        }

        /// <summary>言葉の後ろに、小さな灰色の読みを添える（ガイドブックのルビの代わり）</summary>
        string Y(string word, string yomi)
        {
            return word + "<size=14><color=#AEB4BE>（" + yomi + "）</color></size>";
        }

        public void BuildGuide()
        {
            Init();
            if (guideTitle != null) return;
            // 初心者が局と半荘の進み方を追えるよう、2 ページ目を「1 局の流れ」、最後のページを「読み方」にする。
            // 読みの特殊な言葉にはそのページで最初に出る所に小さな灰色の読みを添える（Y。uGUI の Text にルビは無いので、後ろに添える）
            guideTitle = new string[] { "遊び方", "1 局の流れ", "次の局と対局の終わり", "ボタンの意味", "役（よく出る物）", "役（2 翻から）", "役（大きい物）", "点数のめやす", "読み方" };
            guideBody = new string[9];
            guideBody[0] =
                // 行は手で改行する（自動の折り返しだと読みや語が行をまたいで割れるため）。続きの行は全角スペースで始める
                "・" + Y("牌", "パイ") + "は " + Y("萬子", "マンズ") + "・" + Y("筒子", "ピンズ") + "・" + Y("索子", "ソーズ") + " の 1〜9 と\n" +
                "　字の牌（東南西北・白發中）。読めない字は 9 ページの「読み方」へ\n" +
                "・手の 13 枚に 1 枚引いて、1 枚捨てる。これを順番にくり返します\n" +
                "・「同じ牌 3 枚」か「続き番号 3 枚」の組を 4 つと、同じ牌 2 枚を 1 組\n" +
                "　あわせて 14 枚で上がり\n" +
                "・続き番号は同じ種類の数だけ（例: 3・4・5 筒）\n" +
                "　字の牌は続き番号になりません\n" +
                "・上がるには「" + Y("役", "ヤク") + "」が 1 つ以上要ります（役のページ）\n" +
                "・人の捨てた牌をもらうことを「" + Y("鳴く", "なく") + "」と言います\n" +
                "　（ポン・チー・カン）\n" +
                "・鳴かずに「あと 1 枚」（テンパイ）になったら\n" +
                "　リーチすれば役になります\n" +
                "<color=#AEB4BE>局の進み方と、対局の終わり方は次のページ</color>";
            guideBody[1] =
                "・はじめは全員 25000 点。各局で 1 人が「" + Y("親", "オヤ") + "」\n" +
                "　ほかの 3 人が「" + Y("子", "コ") + "」\n" +
                "・親はその局で「" + Y("東", "トン") + "」の風の人。親は上がると点が 1.5 倍\n" +
                "・13 枚ずつ配られ、親から引いて捨てます。番は右の人へ回ります\n" +
                "・だれかが上がるか、山（中央の「残り」）が 0 になると局が終わり\n" +
                "・ツモで上がると 3 人が払う\n" +
                "　ロンは、その牌を捨てた人が 1 人で払う\n" +
                "・山が 0 で終わるのが「" + Y("流局", "リュウキョク") + "」\n" +
                "　テンパイでない人が、テンパイの人に払う\n" +
                "<color=#AEB4BE>あなたの風と場の風は、手元の帯に出ています\n次の局への進み方は次のページ</color>";
            // 1 ページに収まらないので分けている（本文は見える 16 行まで）
            guideBody[2] =
                "・親が上がるか、流局で親がテンパイなら、同じ親でもう一度\n" +
                "　（" + Y("本場", "ホンバ") + " +1）\n" +
                "・途中で流れたとき（九種九牌など）も、同じ親でもう一度\n" +
                "・それ以外は、親が右の人に替わって次の局へ\n" +
                "　（流局のときは、親が替わっても " + Y("本場", "ホンバ") + " +1）\n" +
                "・東 1〜4 局（" + Y("東場", "トンバ") + "）→ 南 1〜4 局（" + Y("南場", "ナンバ") + "）で\n" +
                "　" + Y("半荘", "ハンチャン") + " が終わり（8 局）\n" +
                "・長さは始める前に選べます（4 局・8 局・16 局）\n" +
                "・終わったとき、点の多い順に順位が決まります\n" +
                "・ふつうの卓では、0 点より下の人が出るとそこで終わり\n" +
                "　（初心者卓では続ける）";
            guideBody[3] =
                "<b>ポン</b>　人の捨てた牌で、同じ牌 3 枚にする\n" +
                "<b>チー</b>　左の人の捨てた牌で、続き番号 3 枚にする\n" +
                "<color=#AEB4BE>　左の人の次が自分の番なので、チーは左の人の牌だけ</color>\n" +
                "<b>カン</b>　同じ牌 4 枚にする\n" +
                "<b>リーチ</b>　あと 1 枚のとき、1000 点を出して宣言\n" +
                "<color=#AEB4BE>　それが役になる。リーチの後は手を変えられません\n　（上がれない牌は自動で捨てる）</color>\n" +
                "<b>ロン</b>　人の捨てた牌で上がる\n" +
                "<b>ツモ</b>　自分で引いた牌で上がる\n" +
                "<b>パス</b>　もらわない\n" +
                "<b>流す</b>　最初の番で、1・9・字の牌が 9 種類以上なら\n" +
                "<color=#AEB4BE>　配り直せる（親はそのまま）</color>\n" +
                "<color=#AEB4BE>ポン・チー・カン（人の牌）で鳴くと、リーチはできなくなります</color>";
            guideBody[4] =
                YakuLine(MjYaku.Y_Riichi, Y("1 翻", "ハン")) + YakuLine(MjYaku.Y_MenzenTsumo, "1 翻") + YakuLine(MjYaku.Y_Tanyao, "1 翻") +
                YakuLine(MjYaku.Y_Pinfu, "1 翻") +
                "<b>" + Y("役牌", "ヤクハイ") + "</b>　1 翻\n<color=#AEB4BE>　" + Y("白", "ハク") + "・" + Y("發", "ハツ") + "・" + Y("中", "チュン") + "、場の風・自分の風を 3 枚</color>\n" +
                "<b>" + Y(yakuName[MjYaku.Y_Ippatsu], "イッパツ") + "</b>　1 翻\n<color=#AEB4BE>　" + yakuNote[MjYaku.Y_Ippatsu] + "</color>\n" +
                YakuLine(MjYaku.Y_Iipeikou, "1 翻") +
                "<color=#AEB4BE>ドラ・" + Y("赤ドラ", "アカドラ") + "・" + Y("裏ドラ", "ウラドラ") + "は役ではありません\n　（役があると点が増える）</color>";
            guideBody[5] =
                YakuLine(MjYaku.Y_Chiitoi, "2 翻") + YakuLine(MjYaku.Y_Toitoi, "2 翻") + YakuLine(MjYaku.Y_Sanshoku, "2 翻（鳴くと 1 翻）") +
                YakuLine(MjYaku.Y_Ittsu, "2 翻（鳴くと 1 翻）") + YakuLine(MjYaku.Y_Chanta, "2 翻（鳴くと 1 翻）") + YakuLine(MjYaku.Y_Sanankou, "2 翻") +
                YakuLine(MjYaku.Y_Honitsu, "3 翻（鳴くと 2 翻）") + YakuLine(MjYaku.Y_Chinitsu, "6 翻（鳴くと 5 翻）");
            guideBody[6] =
                "<color=#AEB4BE>" + Y("役満", "ヤクマン") + "（32000 点。親は 48000 点）</color>\n" +
                YakuLine(MjYaku.Y_Kokushi, "") + YakuLine(MjYaku.Y_Suuankou, "") + YakuLine(MjYaku.Y_Daisangen, "") +
                YakuLine(MjYaku.Y_Tsuuiisou, "") + YakuLine(MjYaku.Y_Ryuuiisou, "") +
                "<color=#AEB4BE>ほかに " + Y("小四喜", "ショウスーシー") + "・" + Y("大四喜", "ダイスーシー") + "・" + Y("清老頭", "チンロートー") + "\n" +
                Y("四槓子", "スーカンツ") + "・" + Y("九蓮宝燈", "チューレンポートー") + "\n" + Y("天和", "テンホー") + "・" + Y("地和", "チーホー") + "</color>";
            guideBody[7] =
                // 列をそろえる表にせず、「翻 → 点」の 1 行ずつにする（列の間隔が行ごとにずれて見えるため）
                "<color=#AEB4BE>子（親でない人）の点。親は 1.5 倍</color>\n" +
                "<color=#AEB4BE>" + Y("翻", "ハン") + " = 役とドラの数の合計。多いほど高い</color>\n" +
                "1〜4 翻 → <b>1000〜7700 点</b>くらい（形で変わる）\n" +
                "5 翻（" + Y("満貫", "マンガン") + "） → <b>8000 点</b>\n" +
                "6〜7 翻（" + Y("跳満", "ハネマン") + "） → <b>12000 点</b>\n" +
                "8〜10 翻（" + Y("倍満", "バイマン") + "） → <b>16000 点</b>\n" +
                "11〜12 翻（" + Y("三倍満", "サンバイマン") + "） → <b>24000 点</b>\n" +
                "役満 → <b>32000 点</b>\n" +
                "<color=#AEB4BE>" + Y("本場", "ホンバ") + ": 親が続く・流局で増え、1 本場ごとに上がり +300 点</color>\n" +
                "<color=#AEB4BE>場のリーチ棒: リーチで出した 1000 点。次に上がった人がもらう</color>\n" +
                "<color=#AEB4BE>ドラは「ドラ表示」の牌の次の牌（手牌では印で分かる）</color>";
            guideBody[8] =
                "<b>風と字の牌</b>\n" +
                "東 トン・南 ナン・西 シャー・北 ペー・白 ハク・發 ハツ・中 チュン\n" +
                "<b>数</b>（例: 一萬 イーワン・1 筒 イーピン・1 索 イーソー）\n" +
                "1 イー・2 リャン・3 サン・4 スー・5 ウー\n" +
                "6 ロー・7 チー・8 パー・9 キュー\n" +
                "<b>局と点</b>\n" +
                "局 キョク・親 オヤ・子 コ・本場 ホンバ・流局 リュウキョク・翻 ハン\n" +
                "半荘 ハンチャン・東風戦 トンプウセン・一荘戦 イーチャンセン\n" +
                "東場 トンバ・南場 ナンバ・場風 バカゼ・自風 ジカゼ\n" +
                "満貫 マンガン・跳満 ハネマン・倍満 バイマン・役満 ヤクマン\n" +
                "<b>結果の板に出る物</b>\n" +
                "九種九牌 キュウシュキュウハイ・四風連打 スーフォンレンダ\n" +
                "四家立直 スーチャリーチ・四開槓 スーカイカン\n" +
                "流し満貫 ナガシマンガン・頭ハネ アタマハネ\n" +
                "責任払い セキニンバライ";
            // 半角スペースで行が折れて「1 / 枚」と分かれないよう、スペースはノーブレークスペース（U+00A0）にする
            for (int i = 0; i < guideBody.Length; i++) guideBody[i] = guideBody[i].Replace(" ", " ");
        }

        public string YakuName(int id)
        {
            if (id < 0 || id >= yakuName.Length) return "?";
            return yakuName[id];
        }

        public string AbortName(int reason)
        {
            if (reason == 2) return AbortSuufon;
            if (reason == 3) return AbortSuuchaRiichi;
            if (reason == 4) return AbortSuukaikan;
            return AbortKyuushu;
        }

        public string Wind(int w) { return windName[w & 3]; }

        /// <summary>自風・場風の行（自風 mine・場風 field。0〜3 が東南西北）。</summary>
        /// <summary>短い自風・場風の表記（凡例・待ちの行と同じ行に添える）。</summary>
        public string WindShort(int mine, int field)
        {
            return WindMinePre + Wind(mine) + "・場の風 " + Wind(field);
        }

        public string WindLine(int mine, int field)
        {
            string m = Wind(mine), f = Wind(field);
            string note = (mine & 3) == (field & 3) ? WindNoteSamePre + m + WindNoteSamePost : WindNote;
            return WindMinePre + m + WindFieldPre + f + note;
        }

        public string RoundName(int roundIndex)
        {
            return windName[(roundIndex / 4) & 3] + " " + ((roundIndex % 4) + 1) + " " + LabelKyoku;
        }
    }
}
