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

// ルールの処理（MjWall・MjAgari・MjYaku・MjCalls）の .NET のテスト。
// 牌の書き方: 数字＋色（m 萬子・p 筒子・s 索子・z 字牌 1 東 2 南 3 西 4 北 5 白 6 發 7 中）。0 は赤 5。
// 副露: "chi:123m pon:777z minkan:3333s ankan:2222p kakan:4444m"
using System;
using System.Collections.Generic;
using JanTable;

static class P
{
    static int pass, fail;
    static List<string> failed = new List<string>();
    static MjAgari ag;
    static MjYaku yk;
    static MjCalls cl;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++;
        else { fail++; failed.Add(name + " " + detail); Console.WriteLine("NG: " + name + " " + detail); }
    }

    static int Kind(int n, char suit)
    {
        int b = suit == 'm' ? 0 : suit == 'p' ? 9 : suit == 's' ? 18 : 27;
        return b + n - 1;
    }

    // 文字列から kind の並び（赤は -1-kind で印を付ける）
    static List<int> ParseKinds(string s)
    {
        var res = new List<int>();
        var digits = new List<int>();
        foreach (char ch in s)
        {
            if (ch >= '0' && ch <= '9') digits.Add(ch - '0');
            else if (ch == 'm' || ch == 'p' || ch == 's' || ch == 'z')
            {
                foreach (int d in digits)
                {
                    if (d == 0) res.Add(-1 - Kind(5, ch));
                    else res.Add(Kind(d, ch));
                }
                digits.Clear();
            }
        }
        return res;
    }

    static int[] used = new int[34];
    static int IdOf(int code)
    {
        if (code < 0)
        {
            int k = -1 - code;
            return k * 4; // 赤は各 5 の最初の 1 枚
        }
        int kind = code;
        bool five = kind < 27 && kind % 9 == 4;
        int start = five ? 1 : 0;
        int id = kind * 4 + start + used[kind];
        used[kind]++;
        return id;
    }

    static int[] Counts(string s)
    {
        var c = new int[34];
        foreach (int code in ParseKinds(s)) c[code < 0 ? -1 - code : code]++;
        return c;
    }

    static int K(string s) { var l = ParseKinds(s); int c = l[0]; return c < 0 ? -1 - c : c; }

    // 評価する。hand は和了牌を含む手の中の牌。
    static bool Ev(string hand, string win, string melds = "", bool tsumo = false, int seat = 1, int round = 0, string flags = "", string dora = "", string ura = "")
    {
        Array.Clear(used, 0, 34);
        yk.ResetInput();
        foreach (int code in ParseKinds(hand)) yk.AddHandId(IdOf(code));
        if (melds.Length > 0)
        {
            foreach (string m in melds.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = m.Split(':');
                int type = parts[0] == "chi" ? 0 : parts[0] == "pon" ? 1 : parts[0] == "minkan" ? 2 : parts[0] == "ankan" ? 3 : 4;
                var ks = ParseKinds(parts[1]);
                int head = int.MaxValue;
                foreach (int code in ks) { int k = code < 0 ? -1 - code : code; if (k < head) head = k; yk.AddMeldId(IdOf(code)); }
                yk.AddMeld(type, head);
            }
        }
        yk.inWinKind = K(win);
        yk.inTsumo = tsumo;
        yk.inSeatWind = seat;
        yk.inRoundWind = round;
        foreach (string f in flags.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (f == "riichi") yk.inRiichi = true;
            if (f == "dbl") yk.inDoubleRiichi = true;
            if (f == "ippatsu") yk.inIppatsu = true;
            if (f == "rinshan") yk.inRinshan = true;
            if (f == "chankan") yk.inChankan = true;
            if (f == "haitei") yk.inHaitei = true;
            if (f == "houtei") yk.inHoutei = true;
            if (f == "tenhou") yk.inTenhou = true;
            if (f == "chiihou") yk.inChiihou = true;
        }
        if (dora.Length > 0) foreach (int code in ParseKinds(dora)) yk.AddDoraIndicator(code < 0 ? -1 - code : code);
        if (ura.Length > 0) foreach (int code in ParseKinds(ura)) yk.AddUraIndicator(code < 0 ? -1 - code : code);
        return yk.Evaluate();
    }

    static string Desc()
    {
        var parts = new List<string>();
        for (int i = 0; i < yk.outYakuCount; i++) parts.Add(yk.GetYakuName(yk.outYakuId[i]) + yk.outYakuHan[i]);
        return "[" + string.Join(",", parts) + "] han=" + yk.outHan + " fu=" + yk.outFu + " ym=" + yk.outYakuman + " ron=" + yk.outRon + " tsumo=" + yk.outTsumoChild + "/" + yk.outTsumoDealer + " valid=" + yk.outValid;
    }

    // 期待: 翻・符・ロンの点（ron<0 なら見ない）・必要な役
    static void Expect(string name, int han, int fu, int ron, params int[] yaku)
    {
        bool ok = yk.outValid && (han < 0 || yk.outHan == han) && (fu < 0 || yk.outFu == fu) && (ron < 0 || yk.outRon == ron);
        foreach (int y in yaku) if (!yk.HasYaku(y)) ok = false;
        Check(name, ok, Desc());
    }

    static void ExpectTsumo(string name, int han, int fu, int child, int dealer, params int[] yaku)
    {
        bool ok = yk.outValid && (han < 0 || yk.outHan == han) && (fu < 0 || yk.outFu == fu) && yk.outTsumoChild == child && yk.outTsumoDealer == dealer;
        foreach (int y in yaku) if (!yk.HasYaku(y)) ok = false;
        Check(name, ok, Desc());
    }

    static void ExpectYakuman(string name, int mult, int ron, params int[] yaku)
    {
        bool ok = yk.outValid && yk.outYakuman == mult && (ron < 0 || yk.outRon == ron);
        foreach (int y in yaku) if (!yk.HasYaku(y)) ok = false;
        Check(name, ok, Desc());
    }

    static void Lacks(string name, params int[] yaku)
    {
        bool ok = true;
        foreach (int y in yaku) if (yk.HasYaku(y)) ok = false;
        Check(name, ok, Desc());
    }

    static void Main()
    {
        ag = new MjAgari();
        yk = new MjYaku { agari = ag };
        cl = new MjCalls { agari = ag };
        var wall = new MjWall();

        TestWall(wall);
        TestAgari();
        TestYaku();
        TestScore();
        TestCalls();
        TestFuzz(wall);
        TestFuzzNaive(wall);
        TestKaraten();

        Console.WriteLine();
        Console.WriteLine("合計 " + (pass + fail) + " 件: 通過 " + pass + " / 失敗 " + fail);
        foreach (var f in failed) Console.WriteLine("  失敗: " + f);
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    static void TestWall(MjWall w)
    {
        // int だけの xorshift が uint の xorshift32 と同じ列か
        w.Init(-7);
        w.rngState = -7;
        uint x = unchecked((uint)-7);
        bool rngSame = true;
        for (int i = 0; i < 1000; i++)
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            int rv = w.NextRandom();
            if (rv != (int)(x & 0x7FFFFFFFu) || unchecked((uint)w.rngState) != x) rngSame = false;
        }
        Check("乱数: int の xorshift が uint 版と一致（負の種）", rngSame);
        w.Init(12345);
        var a = (int[])w.tiles.Clone();
        w.Init(12345);
        bool same = true;
        for (int i = 0; i < 136; i++) if (a[i] != w.tiles[i]) same = false;
        Check("山: 同じ種で同じ並び", same);
        var seen = new bool[136];
        bool perm = true;
        foreach (int t in w.tiles) { if (t < 0 || t >= 136 || seen[t]) perm = false; else seen[t] = true; }
        Check("山: 136 枚が 1 枚ずつ", perm);
        w.Init(54321);
        bool diff = false;
        for (int i = 0; i < 136; i++) if (a[i] != w.tiles[i]) diff = true;
        Check("山: 種が違えば並びが違う", diff);
        Check("山: 最初の残り 122", w.Remaining() == 122);
        for (int i = 0; i < 52; i++) w.Draw();
        Check("山: 配牌 52 枚の後 70", w.Remaining() == 70);
        int r = w.DrawRinshan();
        Check("山: 嶺上牌は王牌の先頭", r == w.tiles[122]);
        Check("山: カン後の残り 69", w.Remaining() == 69);
        Check("山: ドラ表示牌の位置", w.GetDoraIndicator(0) == w.tiles[126] && w.GetUraIndicator(0) == w.tiles[127]);
        Check("山: カンドラ", w.RevealKanDora() == 2 && w.GetDoraIndicator(1) == w.tiles[128]);
        Check("ドラ: 9m→1m", w.DoraFromIndicator(8) == 0);
        Check("ドラ: 北→東", w.DoraFromIndicator(30) == 27);
        Check("ドラ: 中→白", w.DoraFromIndicator(33) == 31);
        Check("ドラ: 5p→6p", w.DoraFromIndicator(13) == 14);
        w.Init(1);
        int cnt = 0;
        while (w.Draw() >= 0) cnt++;
        Check("山: 引ける枚数 122", cnt == 122 && w.Remaining() == 0);
        w.Init(2);
        for (int i = 0; i < 4; i++) w.DrawRinshan();
        Check("山: 嶺上は 4 枚まで", w.DrawRinshan() == -1 && !w.CanKan() && w.Remaining() == 118);
    }

    static void TestAgari()
    {
        Check("分解: 111222333m456p77s は 2 通り以上", ag.Decompose(Counts("111222333m456p77s")) && ag.decompCount >= 2, "count=" + ag.decompCount);
        ag.Decompose(Counts("11123456789999m"));
        Check("分解: 九蓮の形", ag.decompCount >= 1);
        ag.Decompose(Counts("223344m667788p55s"));
        Check("分解: 二盃口の形は七対子でもある", ag.decompCount >= 1 && ag.isChiitoi, "count=" + ag.decompCount + " chiitoi=" + ag.isChiitoi);
        ag.Decompose(Counts("119m19p19s1234567z"));
        Check("分解: 国士", ag.isKokushi && ag.decompCount == 0);
        Check("分解: 七対子に同じ牌 4 枚は不可", !ag.CheckChiitoi(Counts("1111m5577p2299s11z")));
        Check("分解: 和了でない", !ag.Decompose(Counts("1245m456p789s1122z")));
        Check("分解: 副露 4 つの後の 2 枚", ag.Decompose(Counts("55z")) && ag.decompCount == 1);
        Check("分解: 速い判定と一致", ag.IsAgariShape(Counts("111222333m456p77s")) && !ag.IsAgariShape(Counts("1245m456p789s1122z")));

        ag.CalcWaits(Counts("1112345678999m"));
        Check("待ち: 九蓮 9 面", ag.waitCount == 9, "n=" + ag.waitCount);
        ag.CalcWaits(Counts("123456789m1234p"));
        Check("待ち: 1234p は 1p・4p", ag.waitCount == 2 && ag.waitKinds[0] == K("1p") && ag.waitKinds[1] == K("4p"), "n=" + ag.waitCount);
        ag.CalcWaits(Counts("19m19p19s1234567z"));
        Check("待ち: 国士 13 面", ag.waitCount == 13, "n=" + ag.waitCount);
        ag.CalcWaits(Counts("19m19p19s1234566z"));
        Check("待ち: 国士 単騎（中）", ag.waitCount == 1 && ag.waitKinds[0] == K("7z"));
        ag.CalcWaits(Counts("1133m5577p2299s1z"));
        Check("待ち: 七対子の単騎", ag.waitCount == 1 && ag.waitKinds[0] == K("1z"));
        Check("待ち: ノーテン", !ag.CalcWaits(Counts("147m258p369s1234z")));
        ag.CalcWaits(Counts("2223m"));
        Check("待ち: 2223m は 1m・3m・4m", ag.waitCount == 3, "n=" + ag.waitCount);
        // 4 枚使いの単騎（純カラ）: 1111m 23 → 待ちの 1m は 5 枚目になるので除く
        ag.CalcWaits(Counts("1111m"));
        Check("待ち: 1111m は 1m を待ちにしない", ag.waitCount == 0 || Array.IndexOf(ag.waitKinds, 0, 0, ag.waitCount) < 0);
    }

    static void TestYaku()
    {
        // 平和ツモ・立直: 3 翻 20 符 子 700/1300
        Ev("123456m789p234s55p", "4s", tsumo: true, flags: "riichi");
        ExpectTsumo("平和ツモ立直 20 符", 3, 20, 700, 1300, MjYaku.Y_Pinfu, MjYaku.Y_MenzenTsumo, MjYaku.Y_Riichi);
        // 平和ロン 30 符 1 翻 1000
        Ev("234567m345p678s99p", "2m");
        Expect("平和ロン 30 符", 1, 30, 1000, MjYaku.Y_Pinfu);
        // 喰いタン: 副露のロンで 22 符→30 符
        Ev("234m567p678s66s", "7p", melds: "pon:888p");
        Expect("喰いタン 30 符", 1, 30, 1000, MjYaku.Y_Tanyao);
        // 役牌 中
        Ev("123m456p789s77s", "1m", melds: "pon:777z");
        Expect("役牌 中", 1, 30, 1000, MjYaku.Y_Chun);
        // 連風牌（親・東場の東）
        Ev("123m456p789s55s", "5s", melds: "pon:111z", seat: 0, round: 0);
        Expect("連風牌 親 2 翻 30 符 2900", 2, 30, 2900, MjYaku.Y_SeatWind, MjYaku.Y_RoundWind);
        // 一盃口＋平和
        Ev("112233m456p789s55p", "1m");
        Expect("一盃口平和 2 翻 30 符", 2, 30, 2000, MjYaku.Y_Iipeikou, MjYaku.Y_Pinfu);
        // 七対子 25 符
        Ev("1133m5577p2299s11z", "1z");
        Expect("七対子 25 符 1600", 2, 25, 1600, MjYaku.Y_Chiitoi);
        // 子ツモ: 七対子＋ツモ 3 翻 25 符 = 800/1600
        Ev("1133m5577p2299s11z", "1z", tsumo: true);
        ExpectTsumo("七対子ツモ 3 翻 25 符 800/1600", 3, 25, 800, 1600, MjYaku.Y_Chiitoi, MjYaku.Y_MenzenTsumo);
        // 二盃口と七対子の両方の形: 二盃口を採る（4 翻 40 符→満貫）
        Ev("223344m667788p55s", "5s");
        Expect("二盃口を七対子より優先", 4, 40, 8000, MjYaku.Y_Ryanpeikou, MjYaku.Y_Tanyao);
        Lacks("二盃口のとき七対子は付かない", MjYaku.Y_Chiitoi, MjYaku.Y_Iipeikou);
        // 暗刻と順子の取り方: ツモなら三暗刻（3 翻 40 符）
        Ev("111222333m456p77s", "3m", tsumo: true);
        ExpectTsumo("三暗刻の取り方（ツモ）", 3, 40, 1300, 2600, MjYaku.Y_Sanankou, MjYaku.Y_MenzenTsumo);
        // ロンなら一盃口の取り方（立直＋一盃口 2 翻 40 符 2600）が上
        Ev("111222333m456p77s", "3m", flags: "riichi");
        Expect("一盃口の取り方（ロン）", 2, 40, 2600, MjYaku.Y_Iipeikou, MjYaku.Y_Riichi);
        // 両面とペンチャンの取り方: 123345m の 3m は 123 のペンチャンにも 345 の両面にも取れる → 両面で平和（立直平和 2 翻 30 符 2000）
        Ev("123345m678p234s99p", "3m", flags: "riichi");
        Expect("両面に取って平和", 2, 30, 2000, MjYaku.Y_Pinfu, MjYaku.Y_Riichi);
        Check("採った待ちは両面", yk.outWaitType == MjYaku.W_Ryanmen, Desc());
        // 嵌張しか無い形: 13m に 2m（立直のみ 40 符 1300）
        Ev("123m456p789s234s99p", "2m", flags: "riichi");
        Expect("嵌張は平和にならない 40 符", 1, 40, 1300, MjYaku.Y_Riichi);
        Lacks("嵌張は平和にならない", MjYaku.Y_Pinfu);
        // 三色同順（門前 2 翻・雀頭が中なので平和なし）40 符 2600
        Ev("123m123p123s456m77z", "6m");
        Expect("三色同順 門前", 2, 40, 2600, MjYaku.Y_Sanshoku);
        Ev("123m123p456m77z", "6m", melds: "chi:123s");
        Expect("三色同順 喰い下がり 1 翻", 1, 30, 1000, MjYaku.Y_Sanshoku);
        // 一気通貫＋平和 3 翻 30 符 3900
        Ev("123456789m234p55s", "4p");
        Expect("一気通貫平和", 3, 30, 3900, MjYaku.Y_Ittsu, MjYaku.Y_Pinfu);
        // 混全帯么九 2 翻 50 符 3200（ペンチャン）
        Ev("12399m789p999s333z", "3m");
        Expect("混全帯么九", 2, 50, 3200, MjYaku.Y_Chanta);
        // 純全帯么九＋平和 4 翻 30 符 7700（切り上げ満貫なし）
        Ev("123789m123p78911s", "9s");
        Expect("純全帯么九平和 7700", 4, 30, 7700, MjYaku.Y_Junchan, MjYaku.Y_Pinfu);
        Lacks("純全帯のとき混全帯は付かない", MjYaku.Y_Chanta);
        // 混老頭・対々和・三暗刻（副露 1 つ）→ 6 翻 跳満 12000
        Ev("999p333z444z99s", "9s", melds: "pon:111m");
        Expect("混老頭対々三暗刻", 6, -1, 12000, MjYaku.Y_Honroutou, MjYaku.Y_Toitoi, MjYaku.Y_Sanankou);
        // 混一色（副露）＋中 3 翻 30 符 3900
        Ev("123m345m66m789m", "9m", melds: "pon:777z");
        Expect("混一色 喰い下がり", 3, 30, 3900, MjYaku.Y_Honitsu, MjYaku.Y_Chun);
        // 清一色（副露）5 翻 満貫
        Ev("234456678p99p", "9p", melds: "chi:123p");
        Expect("清一色 喰い下がり", 5, -1, 8000, MjYaku.Y_Chinitsu);
        // 小三元＋白＋發 4 翻 50 符 満貫
        Ev("555666z77z123m456p", "6p");
        Expect("小三元", 4, 50, 8000, MjYaku.Y_Shousangen, MjYaku.Y_Haku, MjYaku.Y_Hatsu);
        // 三色同刻＋三暗刻＋断么九 5 翻 満貫
        Ev("222m222p222s345m66s", "3m");
        Expect("三色同刻", 5, -1, 8000, MjYaku.Y_SanshokuDoukou, MjYaku.Y_Sanankou, MjYaku.Y_Tanyao);
        // 三槓子
        Ev("234m55p", "5p", melds: "minkan:6666s ankan:2222p kakan:8888m");
        Expect("三槓子", -1, -1, -1, MjYaku.Y_Sankantsu);
        // 状況の役
        Ev("234567m345p678s99p", "2m", flags: "houtei");
        Expect("河底撈魚", 2, 30, 2000, MjYaku.Y_Houtei, MjYaku.Y_Pinfu);
        Ev("123456m789p234s55p", "4s", tsumo: true, flags: "haitei");
        Expect("海底摸月", 3, 20, -1, MjYaku.Y_Haitei, MjYaku.Y_Pinfu, MjYaku.Y_MenzenTsumo);
        Ev("234m567p678s66s", "6s", melds: "ankan:8888p", tsumo: true, flags: "rinshan");
        // 嶺上開花＋ツモ＋断么九: 符 20+2+ 暗槓 16 +単騎 2 = 40 → 3 翻 40 符 1300/2600
        ExpectTsumo("嶺上開花", 3, 40, 1300, 2600, MjYaku.Y_Rinshan, MjYaku.Y_MenzenTsumo, MjYaku.Y_Tanyao);
        Ev("234567m345p678s99p", "2m", flags: "riichi chankan");
        Expect("槍槓", 3, 30, 3900, MjYaku.Y_Chankan, MjYaku.Y_Riichi, MjYaku.Y_Pinfu);
        Ev("234567m345p678s99p", "2m", flags: "dbl ippatsu");
        Expect("ダブル立直一発", 4, 30, 7700, MjYaku.Y_DoubleRiichi, MjYaku.Y_Ippatsu, MjYaku.Y_Pinfu);
        Lacks("ダブル立直のとき立直は付かない", MjYaku.Y_Riichi);
        Ev("234567m345p678s99p", "2m", flags: "ippatsu");
        Lacks("立直なしの一発は付かない", MjYaku.Y_Ippatsu);
        // ドラ・赤ドラ・裏ドラ
        Ev("234m067p678s66s", "7p", melds: "pon:888p", dora: "3m");
        Expect("ドラ 1 赤 1", 3, 30, 3900, MjYaku.Y_Tanyao, MjYaku.Y_Dora, MjYaku.Y_Aka);
        Ev("234567m345p678s99p", "2m", flags: "riichi", ura: "8p");
        Expect("裏ドラ 2（9p 対子）", 4, 30, 7700, MjYaku.Y_Ura);
        Ev("234567m345p678s99p", "2m", ura: "8p");
        Lacks("立直なしでは裏ドラを数えない", MjYaku.Y_Ura);
        // 役なし（ドラだけ）は和了できない
        bool v = Ev("456p789s234m55p", "5p", melds: "chi:123m", dora: "4p");
        Check("役なしは不可（ドラだけ）", !v && yk.outShape, Desc());
        // 符: 暗刻・明刻・么九・嵌張
        Ev("123m456p789s111z99s", "2m", flags: "riichi");
        // 20+10+ 東暗刻 8 +嵌張 2 = 40（東は場風で役牌）
        Expect("符: 嵌張＋么九の暗刻", 2, 40, 2600, MjYaku.Y_RoundWind, MjYaku.Y_Riichi);
        Ev("123m456p789s55s", "5s", melds: "minkan:1111z", seat: 0, round: 0);
        // 20 + 明槓 字 16 + 単騎 2 = 38 → 40、連風 2 翻 → 親 40 符 2 翻 3900
        Expect("符: 明槓の字牌 16 符", 2, 40, 3900, MjYaku.Y_SeatWind, MjYaku.Y_RoundWind);
        Ev("123m456p789s55s", "5s", melds: "ankan:1111z", seat: 0, round: 0);
        // 20 + 10(門前ロン) + 暗槓 字 32 + 単騎 2 = 64 → 70、2 翻 70 符 親 6800 (base 70*16=1120*6=6720→6800)
        Expect("符: 暗槓の字牌 32 符", 2, 70, 6800, MjYaku.Y_SeatWind, MjYaku.Y_RoundWind);
        // 雀頭: 連風牌 4 符
        Ev("123m456p789s234m11z", "4m", seat: 0, round: 0, flags: "riichi");
        // 平和は付かない（雀頭が役牌）。20+10+連風雀頭 4 = 34 → 40、立直 1 翻 親 40 符 2000
        Expect("符: 連風牌の雀頭 4 符", 1, 40, 2000, MjYaku.Y_Riichi);

        // ---- 役満 ----
        Ev("11123456789999m", "9m");
        ExpectYakuman("九蓮宝燈", 1, 32000, MjYaku.Y_Chuuren);
        Ev("119m19p19s1234567z", "1m");
        ExpectYakuman("国士無双", 1, 32000, MjYaku.Y_Kokushi);
        Ev("119m19p19s1234567z", "1m", seat: 0);
        ExpectYakuman("国士無双 親", 1, 48000, MjYaku.Y_Kokushi);
        Ev("111m333p555s777s22z", "7s", tsumo: true);
        ExpectYakuman("四暗刻ツモ", 1, -1, MjYaku.Y_Suuankou);
        Check("四暗刻ツモ 子 8000/16000", yk.outTsumoChild == 8000 && yk.outTsumoDealer == 16000, Desc());
        Ev("111m333p555s777s22z", "7s");
        Expect("四暗刻のシャンポンロンは対々三暗刻", 4, 50, 8000, MjYaku.Y_Toitoi, MjYaku.Y_Sanankou);
        Lacks("シャンポンロンは四暗刻でない", MjYaku.Y_Suuankou);
        Ev("555666777z123m99p", "9p");
        ExpectYakuman("大三元", 1, 32000, MjYaku.Y_Daisangen);
        Ev("11223344556677z", "7z");
        ExpectYakuman("字一色（七対子）", 1, 32000, MjYaku.Y_Tsuuiisou);
        Ev("223344666888s66z", "6z");
        ExpectYakuman("緑一色", 1, 32000, MjYaku.Y_Ryuuiisou);
        Ev("111999m111p99911s", "1s");
        ExpectYakuman("清老頭＋四暗刻単騎（複合 2 倍）", 2, 64000, MjYaku.Y_Chinroutou, MjYaku.Y_Suuankou);
        Ev("111222333z44z123m", "3m");
        ExpectYakuman("小四喜", 1, 32000, MjYaku.Y_Shousuushii);
        Ev("111222333444z11m", "1m", melds: "");
        ExpectYakuman("大四喜＋四暗刻単騎（複合 2 倍）", 2, 64000, MjYaku.Y_Daisuushii, MjYaku.Y_Suuankou);
        Ev("11m", "1m", melds: "ankan:2222p minkan:3333s kakan:4444m ankan:5555z");
        ExpectYakuman("四槓子", 1, 32000, MjYaku.Y_Suukantsu);
        Ev("234567m345p678s99p", "2m", tsumo: true, seat: 0, flags: "tenhou");
        ExpectYakuman("天和", 1, -1, MjYaku.Y_Tenhou);
        Check("天和 親ツモ 16000 オール", yk.outTsumoChild == 16000, Desc());
        Ev("234567m345p678s99p", "2m", tsumo: true, seat: 2, flags: "chiihou");
        ExpectYakuman("地和", 1, -1, MjYaku.Y_Chiihou);
        // 数え役満
        // 立直 1・ツモ 1・平和 1・二盃口 3・清一色 6 = 12 翻、ドラ 2（6m 表示→7m 対子）で 14 翻 → 数え役満 子ツモ 8000/16000
        Ev("11223344556677m", "1m", tsumo: true, flags: "riichi", dora: "6m");
        ExpectTsumo("数え役満", 14, -1, 8000, 16000, MjYaku.Y_Ryanpeikou, MjYaku.Y_Chinitsu, MjYaku.Y_Pinfu);
        Check("数え役満の区分", yk.outLimit == MjYaku.L_Yakuman && yk.outYakuman == 0, Desc());
        // 二盃口の形の清一色で七対子（25 符）より二盃口を採る
    }

    static void TestScore()
    {
        Check("基本点 1 翻 30 符 = 240", yk.BasePoints(1, 30) == 240);
        Check("基本点 4 翻 30 符 = 1920（切り上げ満貫なし）", yk.BasePoints(4, 30) == 1920);
        Check("基本点 4 翻 40 符 = 満貫", yk.BasePoints(4, 40) == 2000);
        Check("基本点 3 翻 70 符 = 満貫", yk.BasePoints(3, 70) == 2000);
        Check("基本点 6 翻 = 跳満", yk.BasePoints(6, 30) == 3000);
        Check("基本点 8 翻 = 倍満", yk.BasePoints(8, 30) == 4000);
        Check("基本点 11 翻 = 三倍満", yk.BasePoints(11, 30) == 6000);
        Check("基本点 13 翻 = 数え役満", yk.BasePoints(13, 30) == 8000);
        Check("区分 13 翻は役満", yk.LimitOf(13, 30) == MjYaku.L_Yakuman);
        Check("区分 3 翻 70 符は満貫", yk.LimitOf(3, 70) == MjYaku.L_Mangan);
        Check("100 点の切り上げ", yk.Ceil100(2880) == 2900 && yk.Ceil100(2900) == 2900);

        // 支払い: 子のロン 1000 点・2 本場・供託 1 本
        Ev("234567m345p678s99p", "2m");
        var d = new int[4];
        yk.CalcPayments(1, 3, 0, 2, 1, d);
        Check("支払い: 子ロン 2 本場 供託 1", d[1] == 2600 && d[3] == -1600 && d[0] == 0 && d[2] == 0, string.Join(",", d));
        // 子のツモ 3 翻 20 符 700/1300、1 本場
        Ev("123456m789p234s55p", "4s", tsumo: true, flags: "riichi", seat: 1);
        yk.CalcPayments(1, -1, 0, 1, 0, d);
        Check("支払い: 子ツモ 1 本場", d[0] == -1400 && d[2] == -800 && d[3] == -800 && d[1] == 3000, string.Join(",", d));
        // 親のツモ 3 翻 20 符 1300 オール
        Ev("123456m789p234s55p", "4s", tsumo: true, flags: "riichi", seat: 0);
        yk.CalcPayments(2, -1, 2, 0, 0, d);
        Check("支払い: 親ツモ 1300 オール", d[0] == -1300 && d[1] == -1300 && d[3] == -1300 && d[2] == 3900, string.Join(",", d));
        // 親の満貫ロン 12000・子の跳満ロン 12000・倍満 16000・三倍満 24000
        Ev("234m567p678s66s", "6s", melds: "chi:234p", dora: "5z", seat: 0);
        Check("親ロン 1 翻 30 符 1500", yk.outRon == 1500, Desc());
    }

    static void TestCalls()
    {
        // チー: 上家からだけ
        var c = Counts("2456m123p456s789s1z");
        int n = cl.FindChi(1, 0, c, K("3m"), false, false);
        Check("チー: 3m に 234m・345m", n == 2 && cl.chiStarts[0] == K("2m") && cl.chiStarts[1] == K("3m"), "n=" + n);
        Check("チー: 対面からは不可", cl.FindChi(1, 3, c, K("3m"), false, false) == 0);
        Check("チー: 立直中は不可", cl.FindChi(1, 0, c, K("3m"), true, false) == 0);
        Check("チー: 字牌は不可", cl.FindChi(1, 0, Counts("11z22z"), K("1z"), false, false) == 0);
        Check("チー: 色をまたがない（78m12p に 9m は 789m だけ）", cl.FindChi(1, 0, Counts("78m12p"), K("9m"), false, false) == 1 && cl.chiStarts[0] == K("7m"));
        Check("チー: 色をまたがない（89m に 1p は不可）", cl.FindChi(1, 0, Counts("89m23s"), K("1p"), false, false) == 0);
        // 喰い替え: 手が 1234m で 1m をチーすると、残り 1m・4m がどちらも喰い替え → 不可
        Check("チー: 喰い替えしか残らないなら不可", cl.FindChi(1, 0, Counts("1234m"), K("1m"), false, false) == 0);
        Check("喰い替え: 345m を 3m で鳴いて 6m は不可", cl.IsKuikae(MjCalls.C_Chi, K("3m"), K("3m"), K("6m")));
        Check("喰い替え: 345m を 5m で鳴いて 2m は不可", cl.IsKuikae(MjCalls.C_Chi, K("5m"), K("3m"), K("2m")));
        Check("喰い替え: 345m を 4m（嵌張）で鳴いて 7m は可", !cl.IsKuikae(MjCalls.C_Chi, K("4m"), K("3m"), K("7m")));
        Check("喰い替え: 789m を 7m で鳴いて 1p は可（筋は色をまたがない）", !cl.IsKuikae(MjCalls.C_Chi, K("7m"), K("7m"), K("1p")));
        Check("喰い替え: ポンの現物", cl.IsKuikae(MjCalls.C_Pon, K("5p"), K("5p"), K("5p")));
        // ポン・明槓
        var c2 = Counts("55p666s123m789p11z");
        Check("ポン: 可", cl.CanPon(c2, K("5p"), false, false));
        Check("ポン: 1 枚では不可", !cl.CanPon(c2, K("1m"), false, false));
        Check("ポン: 立直中は不可", !cl.CanPon(c2, K("5p"), true, false));
        Check("ポン: 河底は不可", !cl.CanPon(c2, K("5p"), false, true));
        Check("明槓: 可", cl.CanMinkan(c2, K("6s"), false, false, true));
        Check("明槓: 2 枚では不可", !cl.CanMinkan(c2, K("5p"), false, false, true));
        Check("明槓: カンの上限では不可", !cl.CanMinkan(c2, K("6s"), false, false, false));
        // 暗槓・加槓
        var c3 = Counts("1111m456p789s23s55p");
        int nk = cl.FindSelfKans(c3, K("1m"), false, true, new int[] { 1, 0, 0, 0 }, new int[] { K("9z") > 33 ? 0 : 0, 0, 0, 0 }, 0);
        Check("暗槓: 候補", nk == 1 && cl.kanKinds[0] == K("1m") && cl.kanMeldIndex[0] == -1);
        Check("暗槓: 立直中・待ちが変わらない", cl.FindSelfKans(c3, K("1m"), true, true, new int[4], new int[4], 0) == 1);
        var c4 = Counts("11113m456p789s55p");
        Check("暗槓: 立直中・待ちが変わるなら不可", cl.FindSelfKans(c4, K("1m"), true, true, new int[4], new int[4], 0) == 0);
        Check("暗槓: 立直中・ツモ牌でないなら不可（送り槓）", cl.FindSelfKans(c3, K("4p"), true, true, new int[4], new int[4], 0) == 0);
        var c5 = Counts("5p123m789s23s");
        int nk2 = cl.FindSelfKans(c5, K("5p"), false, true, new int[] { MjCalls.C_Pon, 0, 0, 0 }, new int[] { K("5p"), 0, 0, 0 }, 1);
        Check("加槓: 候補", nk2 == 1 && cl.kanKinds[0] == K("5p") && cl.kanMeldIndex[0] == 0);
        Check("加槓: カンの上限では不可", cl.FindSelfKans(c5, K("5p"), false, false, new int[] { MjCalls.C_Pon, 0, 0, 0 }, new int[] { K("5p"), 0, 0, 0 }, 1) == 0);
        // 立直の宣言牌
        int nr = cl.FindRiichiDiscards(Counts("123456m789p23s55p1z"));
        Check("立直: 1z を切ってテンパイ", nr == 1 && cl.riichiDiscards[0] == K("1z"), "n=" + nr);
        // フリテン
        var c6 = Counts("123456m789p23s55p");
        Check("フリテン: 4s を捨てている", cl.IsDiscardFuriten(c6, new int[] { K("9m"), K("4s") }, 2));
        Check("フリテン: 待ちを捨てていない", !cl.IsDiscardFuriten(c6, new int[] { K("9m"), K("5s") }, 2));
        Check("フリテン: 同巡の見逃し", cl.IsFuriten(c6, new int[0], 0, true, false));
        Check("フリテン: 立直後の見逃し", cl.IsFuriten(c6, new int[0], 0, false, true));
        Check("フリテン: なし", !cl.IsFuriten(c6, new int[0], 0, false, false));
        Check("待ち: IsWait", ag.IsWait(c6, K("1s")) && !ag.IsWait(c6, K("2s")));
        // 九種九牌
        Check("九種九牌: 9 種", cl.IsKyuushu(Counts("19m19p1s12345z258m")));
        Check("九種九牌: 8 種は不可", !cl.IsKyuushu(Counts("19m19p1234z25588m")));
    }


    // 副露の 4 枚目を待つ空テンパイ
    static void TestKaraten()
    {
        var mc = new int[34];
        // 555m をポンして、手の中の 5m で単騎（＋ほかの副露 3 つ）
        ag.MeldsToCounts(new int[] { 1, 0, 0, 0 }, new int[] { K("5m"), K("1p"), K("4p"), K("7p") }, 4, mc);
        Check("MeldsToCounts: ポン 3 枚・チー 1 枚ずつ", mc[K("5m")] == 3 && mc[K("1p")] == 1 && mc[K("9p")] == 1);
        var h = Counts("5m");
        Check("空テンパイ: 副露を見ないとテンパイ", ag.CalcWaits(h) && ag.waitCount == 1);
        Check("空テンパイ: 副露を見ると 5m を待ちにしない", !ag.CalcWaitsWithMelds(h, mc) && ag.waitCount == 0);
        Check("空テンパイ: IsTenpaiWithMelds", !ag.IsTenpaiWithMelds(h, mc) && ag.IsTenpai(h));
        // チーで 5m を 1 枚使っているだけなら、5m 単騎はまだ待ち（手 1・副露 1）
        ag.MeldsToCounts(new int[] { 0 }, new int[] { K("3m") }, 1, mc);
        var h2 = Counts("5m123456789p");
        Check("空テンパイ: 4 枚に届かなければ待ち", ag.CalcWaitsWithMelds(h2, mc) && ag.waitCount == 1 && ag.waitKinds[0] == K("5m"));
        // 加槓・暗槓は 4 枚。待ちのうち副露で尽きた物だけ外す: 23p 待ち 1p・4p、4p を 4 枚槓子にしている
        ag.MeldsToCounts(new int[] { 4 }, new int[] { K("4p") }, 1, mc);
        var h3 = Counts("23p555m666m77z");
        Check("空テンパイ: 尽きた 4p だけ外す", ag.CalcWaitsWithMelds(h3, mc) && ag.waitCount == 1 && ag.waitKinds[0] == K("1p"), "n=" + ag.waitCount);
    }

    // ---- 素朴な参照の実装（テストだけ。再帰で全部試す。速さの工夫なし） ----
    static bool NaiveMelds(int[] c)
    {
        int k = -1;
        for (int i = 0; i < 34; i++) if (c[i] > 0) { k = i; break; }
        if (k < 0) return true;
        if (c[k] >= 3) { c[k] -= 3; bool r = NaiveMelds(c); c[k] += 3; if (r) return true; }
        if (k < 27 && k % 9 <= 6 && c[k + 1] > 0 && c[k + 2] > 0)
        {
            c[k]--; c[k + 1]--; c[k + 2]--;
            bool r = NaiveMelds(c);
            c[k]++; c[k + 1]++; c[k + 2]++;
            if (r) return true;
        }
        return false;
    }

    static bool NaiveAgari(int[] c)
    {
        int total = 0;
        for (int i = 0; i < 34; i++) total += c[i];
        if (total % 3 != 2) return false;
        if (total == 14)
        {
            int pairs = 0; bool other = false;
            for (int i = 0; i < 34; i++) { if (c[i] == 2) pairs++; else if (c[i] != 0) other = true; }
            if (pairs == 7 && !other) return true;
            if (ag.CheckKokushi(c)) return true;
        }
        for (int p = 0; p < 34; p++)
        {
            if (c[p] < 2) continue;
            c[p] -= 2;
            bool r = NaiveMelds(c);
            c[p] += 2;
            if (r) return true;
        }
        return false;
    }

    // 速くした判定を、素朴な実装と突き合わせる。手の大きさ（14・11・8・5 枚）と牌の寄せ方を種で変える
    static void TestFuzzNaive(MjWall w)
    {
        int mAgari = 0, mWaits = 0, mTenpai = 0, mRiichi = 0, agariN = 0, tenpaiN = 0;
        var c = new int[34];
        for (int seed = 1; seed <= 30000; seed++)
        {
            w.Init(seed * 7 + 3);
            Array.Clear(c, 0, 34);
            int size = 14 - 3 * (seed % 4);
            int mode = (seed / 4) % 4; // 0 そのまま 1 萬子だけ 2 萬子＋字牌 3 字牌と么九に寄せる
            int n = 0;
            for (int i = 0; i < 136 && n < size; i++)
            {
                int k = w.tiles[i] / 4;
                if (mode == 1 && k >= 9) continue;
                if (mode == 2 && k >= 9 && k < 27) continue;
                if (mode == 3 && !ag.IsTerminalOrHonor(k) && (i % 3 != 0)) continue;
                if (c[k] >= 4) continue;
                c[k]++; n++;
            }
            bool fast = ag.IsAgariShape(c);
            bool dec = ag.Decompose(c);
            bool naive = NaiveAgari(c);
            if (fast != naive || dec != naive) mAgari++;
            if (naive) agariN++;
            // 1 枚抜いて 3n+1 枚にし、待ちを素朴に数える
            int drop = -1; for (int k = 33; k >= 0; k--) if (c[k] > 0) { drop = k; break; }
            c[drop]--;
            ag.CalcWaits(c);
            int wc = ag.waitCount;
            int brute = 0;
            bool listOk = true;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] >= 4) continue;
                c[k]++;
                bool ok = NaiveAgari(c);
                c[k]--;
                if (ok)
                {
                    if (brute >= wc || ag.waitKinds[brute] != k) listOk = false;
                    brute++;
                }
            }
            if (brute != wc || !listOk) mWaits++;
            bool tp = ag.IsTenpai(c);
            if (tp != (brute > 0)) mTenpai++;
            if (tp) tenpaiN++;
            c[drop]++;
            // 立直の宣言牌: 分けて回す版（3 種ずつ）と一度に回す版、素朴な版が一致するか
            if (size == 14)
            {
                var expect = new List<int>();
                for (int k = 0; k < 34; k++)
                {
                    if (c[k] == 0) continue;
                    c[k]--;
                    bool t = false;
                    for (int x = 0; x < 34 && !t; x++)
                    {
                        if (c[x] >= 4) continue;
                        c[x]++; t = NaiveAgari(c); c[x]--;
                    }
                    c[k]++;
                    if (t) expect.Add(k);
                }
                int all = cl.FindRiichiDiscards(c);
                bool same = all == expect.Count;
                for (int i = 0; i < all && same; i++) if (cl.riichiDiscards[i] != expect[i]) same = false;
                cl.RiichiScanBegin();
                int steps = 0;
                while (!cl.RiichiScanStep(c, 3)) steps++;
                if (cl.riichiCount != expect.Count) same = false;
                for (int i = 0; i < cl.riichiCount && same; i++) if (cl.riichiDiscards[i] != expect[i]) same = false;
                if (steps > 5) same = false; // 14 枚なら 3 種ずつで 5 回まで
                if (!same) mRiichi++;
            }
        }
        Check("素朴な実装と一致: 和了の形（30000 手）", mAgari == 0, "mismatch=" + mAgari + " agari=" + agariN);
        Check("素朴な実装と一致: 待ちの一覧", mWaits == 0, "mismatch=" + mWaits);
        Check("素朴な実装と一致: IsTenpai", mTenpai == 0, "mismatch=" + mTenpai + " tenpai=" + tenpaiN);
        Check("素朴な実装と一致: 立直の宣言牌（一度に・分けて）", mRiichi == 0, "mismatch=" + mRiichi);
        Console.WriteLine("素朴な実装との突き合わせ: 和了の形 " + agariN + " 手・テンパイ " + tenpaiN + " 手");
    }

    static void TestFuzz(MjWall w)
    {
        int mismatch = 0, agariCount = 0, evalErr = 0;
        var c = new int[34];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int seed = 1; seed <= 20000; seed++)
        {
            w.Init(seed);
            // 一色に寄せて和了を増やす: 萬子だけ引く
            Array.Clear(c, 0, 34);
            int n = 0;
            for (int i = 0; i < 136 && n < 14; i++)
            {
                int k = w.tiles[i] / 4;
                if (seed % 2 == 0 && k >= 9) continue;
                if (c[k] >= 4) continue;
                c[k]++; n++;
            }
            bool a = ag.Decompose(c);
            bool b = ag.IsAgariShape(c);
            if (a != b) mismatch++;
            if (a)
            {
                agariCount++;
                // 役の評価が例外なく回るか（立直を付けて必ず役あり）
                yk.ResetInput();
                for (int k = 0; k < 34; k++) for (int j = 0; j < c[k]; j++) yk.AddHandId(k * 4 + j);
                int wk = 0; for (int k = 0; k < 34; k++) if (c[k] > 0) { wk = k; break; }
                yk.inWinKind = wk; yk.inRiichi = true; yk.inSeatWind = 1;
                if (!yk.Evaluate()) evalErr++;
            }
            // 13 枚にして、待ち = 1 枚足しで和了の物
            int drop = -1; for (int k = 33; k >= 0; k--) if (c[k] > 0) { drop = k; break; }
            c[drop]--;
            ag.CalcWaits(c);
            int wc = ag.waitCount;
            int brute = 0;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] >= 4) continue;
                c[k]++;
                if (ag.IsAgariShape(c)) brute++;
                c[k]--;
            }
            if (brute != wc) mismatch++;
        }
        sw.Stop();
        Check("自己一貫性: 速い判定・全分解・待ちが一致（20000 手）", mismatch == 0, "mismatch=" + mismatch);
        Check("自己一貫性: 和了の形は立直付きで必ず評価できる", evalErr == 0, "agari=" + agariCount + " err=" + evalErr);
        Console.WriteLine("ファズ: 和了の形 " + agariCount + " 手、" + sw.ElapsedMilliseconds + " ms");
    }
}
