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
    /// 卓の上の 136 個の牌の表示。MjGame の盤面（手牌・河・副露・山・ドラ表示牌）から、牌ごとの置き場所と絵を決める。
    /// 置き場所は席 0 の座標で決め、席 s のオブジェクトは卓の中心を軸に Y 軸で -s*90° 回す（docs/models.md）。
    /// Refresh は盤面が変わった時だけ呼ぶ。前と同じ置き場所・絵の牌は触らない。
    /// 絵は MaterialPropertyBlock の _MainTex_ST（TileFace のマテリアル＝faceMatIndex だけ）で切り替える。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjTileView : UdonSharpBehaviour
    {
        public MjGame game;
        public Transform center;          // 卓の中心（床の高さ）
        public Transform[] tileTf;        // 136。牌の id の順
        public MeshRenderer[] tileR;      // 136
        public Transform lastMark;        // 直前の捨て牌（鳴ける牌）の上に浮かべる印
        public int faceMatIndex = 1;     // TileFace のマテリアルの番号（Editor が Tile.fbx から調べて入れる。Unity に取り込んだ Tile.fbx では 1）
        public Transform respGlow;        // 対象の捨て牌（ポン・チー・ロンを聞かれている牌）の下の橙の光（ボタンの牌の画像の橙の枠（actFrame）と同じ色）
        public Transform doraLabel;       // ドラ表示牌の横の小さな「ドラ」の印（ラシャの上に平らに）

        [System.NonSerialized] public int hiId = -1;   // 持ち上げて光らせる牌（MjTable が Refresh の前に入れる。-1 は無し）
        public int maxApplyPerFrame = 20;             // 1 フレームに動かす牌の上限（対局の最初は 136 個が全部動き、1 フレームが重くなるため）
        [System.NonSerialized] public bool applyPending;
        [System.NonSerialized] int curHi = -1;
        [System.NonSerialized] int viewSeat;

        const float P = 0.0265f;   // 牌の間隔
        const float TH = 0.035f;   // 牌の高さ（寝かせた時の奥行き）
        const float TD = 0.020f;   // 牌の厚さ
        const float Felt = 0.700f; // ラシャの面
        const float WallD = 0.245f;    // 河の 3 段目が山の陰に入らない位置（内側の面 0.2275）
        const float HandZ = -0.300f;
        const float HandX0 = -0.25f;   // 手牌の左端（右隣の席の副露と重ならない位置）
        const float RiverZ = -0.0975f; // 河の 1 段目（内側の端 0.080。中央の表示の端 0.065 の外）
        const float RiverRow = 0.0355f;

        // 置き方
        const int R_Stand = 0;     // 立てる（表がその席の人へ）
        const int R_Up = 1;        // 表を上に寝かせる（その席の人から読める）
        const int R_Down = 2;      // 伏せる
        const int R_UpSide = 3;    // 表を上に、横向き
        const int CellBack = 37;
        const int CellBlank = 38;  // 表の面を無地の白にする（他家の手牌。その席の人の側から見ても中身は見えない）

        [System.NonSerialized] public int refreshCount;
        [System.NonSerialized] public int movedLast;   // 直近の Refresh で動かした牌の数

        [System.NonSerialized] float[] nx, nz, ny;
        [System.NonSerialized] int[] nseat, nrot, ncell;
        [System.NonSerialized] bool[] nvis;
        [System.NonSerialized] float[] lx, lz, ly;
        [System.NonSerialized] int[] lseat, lrot, lcell;
        [System.NonSerialized] bool[] lvis;
        [System.NonSerialized] bool[] used;
        [System.NonSerialized] Quaternion[] rots;   // 席*4 + 置き方
        [System.NonSerialized] Vector3[] rightV, fwdV;
        [System.NonSerialized] MaterialPropertyBlock mpb;
        [System.NonSerialized] int[] tmp;
        [System.NonSerialized] bool inited;

        public void Init()
        {
            if (inited) return;
            inited = true;
            nx = new float[136]; nz = new float[136]; ny = new float[136];
            nseat = new int[136]; nrot = new int[136]; ncell = new int[136]; nvis = new bool[136];
            lx = new float[136]; lz = new float[136]; ly = new float[136];
            lseat = new int[136]; lrot = new int[136]; lcell = new int[136]; lvis = new bool[136];
            used = new bool[136];
            tmp = new int[16];
            for (int i = 0; i < 136; i++) { lcell[i] = -1; lvis[i] = true; lrot[i] = -1; }
            rots = new Quaternion[16];
            rightV = new Vector3[4];
            fwdV = new Vector3[4];
            // Tile.fbx（取り込んだまま）は表の面が -Z 側にある（docs/models.md の「向き」）
            Quaternion baseStand = Quaternion.Euler(0f, 0f, 0f);     // 表が -Z（席 0 の側）
            Quaternion baseUp = Quaternion.Euler(90f, 0f, 0f);       // 表が上、牌の上が卓の中心
            Quaternion baseDown = Quaternion.Euler(-90f, 0f, 0f);    // 伏せる
            Quaternion baseSide = Quaternion.Euler(0f, 90f, 0f) * baseUp;
            for (int s = 0; s < 4; s++)
            {
                Quaternion sr = Quaternion.Euler(0f, -s * 90f, 0f);
                rots[s * 4 + R_Stand] = sr * baseStand;
                rots[s * 4 + R_Up] = sr * baseUp;
                rots[s * 4 + R_Down] = sr * baseDown;
                rots[s * 4 + R_UpSide] = sr * baseSide;
                rightV[s] = sr * Vector3.right;
                fwdV[s] = sr * Vector3.forward;
            }
            mpb = new MaterialPropertyBlock();
        }

        int CellOf(int id)
        {
            if (id == 16) return 34;
            if (id == 52) return 35;
            if (id == 88) return 36;
            return id / 4;
        }

        void Put(int id, int seat, float x, float y, float z, int rot, int cell)
        {
            if (id < 0 || id > 135) return;
            used[id] = true;
            nvis[id] = true;
            nseat[id] = seat; nx[id] = x; ny[id] = y; nz[id] = z; nrot[id] = rot; ncell[id] = cell;
        }

        /// <summary>盤面から置き直す。localSeat はローカルのプレイヤーの席（-1 は見学）。revealMask は手を開いて見せる席のビット（局の結果）。</summary>
        public void Refresh(int localSeat, int revealMask)
        {
            Init();
            refreshCount++;
            for (int i = 0; i < 136; i++) { used[i] = false; nvis[i] = false; }
            int phase = game.phase;
            viewSeat = localSeat >= 0 ? localSeat : 0;
            if (phase == MjGame.P_Idle)
            {
                Apply(999);
                if (respGlow != null && respGlow.gameObject.activeSelf) respGlow.gameObject.SetActive(false);
                if (doraLabel != null && doraLabel.gameObject.activeSelf) doraLabel.gameObject.SetActive(false);
                return;
            }

            for (int s = 0; s < 4; s++)
            {
                PlaceHand(s, localSeat, revealMask);
                PlaceRiver(s);
                PlaceMelds(s);
            }
            PlaceWall();
            // 対象の捨て牌を少し持ち上げる（河の上にある時だけ）
            int hi = hiId;
            bool hiOn = hi >= 0 && hi < 136 && nvis[hi] && nrot[hi] != R_Stand && ny[hi] < Felt + TD;
            if (hiOn) ny[hi] += 0.006f;
            curHi = hiOn ? hi : -1;
            // 1 フレームに動かす牌の数に上限を付ける（対局の最初は 136 個が全部動くため。残りは ApplyMore で次のフレームへ）
            if (Apply(maxApplyPerFrame)) FinishMarks();
        }

        /// <summary>前の Refresh で動かし切れなかった牌の続き（MjTable.Update が毎フレーム呼ぶ）。残りがあれば true。</summary>
        public bool ApplyMore()
        {
            if (!applyPending) return false;
            if (Apply(maxApplyPerFrame)) FinishMarks();
            return applyPending;
        }

        void FinishMarks()
        {
            PlaceLastMark();
            int hi = curHi;
            bool hiOn = hi >= 0;
            if (respGlow != null)
            {
                if (respGlow.gameObject.activeSelf != hiOn) respGlow.gameObject.SetActive(hiOn);
                if (hiOn)
                {
                    respGlow.SetPositionAndRotation(new Vector3(tileTf[hi].position.x, center.position.y + Felt + 0.0012f, tileTf[hi].position.z), rots[nseat[hi] * 4 + nrot[hi]]);
                }
            }
            PlaceDoraLabel();
        }

        // ドラ表示牌（1 枚目）の隣（山の上）に「ドラ表示」のラベル（DoraLabel）。字はローカルのプレイヤーから読める向き
        void PlaceDoraLabel()
        {
            if (doraLabel == null) return;
            MjWall w = game.wall;
            bool on = w.doraRevealed > 0;
            int id = on ? w.GetDoraIndicator(0) : -1;
            on = on && id >= 0 && id < 136 && nvis[id];
            if (doraLabel.gameObject.activeSelf != on) doraLabel.gameObject.SetActive(on);
            if (!on) return;
            int s = nseat[id];
            // ラベルは山の上（ドラ表示牌の隣の、王牌の端の側の伏せた牌の上）に平らに置く。
            // ラシャの上に置くと、座った視点からは 2 段の山に隠れて一部しか見えないため。
            // カンドラは +x の側へ増えるので、ラベルは -x の側（牌 0.5 枚 + ラベルの長さの半分 26.6 mm。ラベルは牌 2 枚分の 53 mm）
            Vector3 p = tileTf[id].position - rightV[s] * (P * 0.5f + 0.0266f);
            p.y = tileTf[id].position.y + TD * 0.5f + 0.0012f;
            doraLabel.SetPositionAndRotation(p, Quaternion.Euler(0f, -viewSeat * 90f, 0f) * Quaternion.Euler(90f, 0f, 0f));
        }

        void PlaceLastMark()
        {
            if (lastMark == null) return;
            int id = -1;
            int ph = game.phase;
            if (ph == MjGame.P_Respond) id = game.respTileId;
            else if (ph == MjGame.P_Turn || ph == MjGame.P_AfterCall)
            {
                int lo = game.evCount - 24; if (lo < 0) lo = 0;
                for (int i = game.evCount - 1; i >= lo; i--)
                {
                    int t = game.evType[i];
                    if (t == MjGame.E_Discard) { id = game.evA[i]; break; }
                    if (t == MjGame.E_Call || t == MjGame.E_RoundStart) break;
                }
            }
            bool on = id >= 0 && id < 136 && nvis[id] && nrot[id] != R_Stand && ny[id] < Felt + TD;
            if (lastMark.gameObject.activeSelf != on) lastMark.gameObject.SetActive(on);
            // 牌の手前の縁（捨てた人の側）のすぐ外、ラシャの近くに置く（表を隠さず、どの牌か分かる）
            if (on) lastMark.position = tileTf[id].position - fwdV[nseat[id]] * 0.026f + Vector3.up * (Felt + 0.007f - tileTf[id].position.y);
        }

        void PlaceHand(int s, int localSeat, int revealMask)
        {
            int n = game.handLen[s];
            if (n > 14) n = 14;
            int drawn = -1;
            if ((game.phase == MjGame.P_Turn) && game.turnSeat == s) drawn = game.drawnId;
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                int id = game.hand[s * 14 + i];
                if (id == drawn) continue;
                // 並べ替え（挿入）
                int j = m;
                while (j > 0 && tmp[j - 1] > id) { tmp[j] = tmp[j - 1]; j--; }
                tmp[j] = id;
                m++;
            }
            bool reveal = ((revealMask >> s) & 1) != 0;
            bool own = s == localSeat;
            int ph = game.phase;
            bool hidePanelHand = own && (ph == MjGame.P_Turn || ph == MjGame.P_AfterCall || ph == MjGame.P_Respond);
            float x0 = HandX0;
            for (int i = 0; i <= m; i++)
            {
                int id;
                float x;
                if (i < m) { id = tmp[i]; x = x0 + i * P; }
                else
                {
                    if (drawn < 0) break;
                    id = drawn; x = x0 + m * P + 0.010f;
                }
                if (reveal) Put(id, s, x, Felt + TD * 0.5f, HandZ, R_Up, CellOf(id));
                else if (own && hidePanelHand) continue; // パネルが出ている間は自分の 3D の手牌を出さない（パネルの裏に透けて 2 重に見えるため）
                else Put(id, s, x, Felt + TH * 0.5f, HandZ, R_Stand, own ? CellOf(id) : CellBlank);
            }
        }

        void PlaceRiver(int s)
        {
            int n = game.rvLen[s];
            int col = 0, row = 0;
            float cx = -3f * P;
            for (int i = 0; i < n; i++)
            {
                int k = s * 32 + i;
                if (game.rvCalled[k]) continue;
                // 1・2 段目は 6 枚。3 段目は右へ 8 枚まで（右端 x≈0.141。右の席の河の 3 段目の左へのはみ出し z≈-0.151 と当たらない）。
                // その先は 3 段目の左へ 2 枚（x≈-0.133 まで。左の席の河の 3 段目と当たらない）、さらに多ければ 4 段目（山の内側の手前）へ
                int lim = row < 2 ? 6 : (row == 2 ? 8 : (row == 3 ? 2 : 99));
                if (col >= lim) { row++; col = 0; cx = -3f * P; }
                int id = game.rvId[k];
                if (row == 3)
                {
                    float lx = -3f * P - (col + 1) * P + P * 0.5f;
                    Put(id, s, lx, Felt + TD * 0.5f, RiverZ - 2 * RiverRow, game.rvRiichi[k] ? R_UpSide : R_Up, CellOf(id));
                    col++;
                    continue;
                }
                float z = RiverZ - (row >= 4 ? 3 : row) * RiverRow;
                if (game.rvRiichi[k])
                {
                    Put(id, s, cx + TH * 0.5f, Felt + TD * 0.5f, z - (TH - P) * 0.5f, R_UpSide, CellOf(id));
                    cx += TH;
                }
                else
                {
                    Put(id, s, cx + P * 0.5f, Felt + TD * 0.5f, z, R_Up, CellOf(id));
                    cx += P;
                }
                col++;
            }
        }

        void PlaceMelds(int s)
        {
            int mc = game.meldCount[s];
            float cx = 0.325f; // 右端から左へ（隣の席の手牌・山との間を空ける）
            for (int m = 0; m < mc; m++)
            {
                int mi = s * 4 + m;
                int type = game.meldType[mi];
                int called = game.meldCalledId[mi];
                int from = game.meldFrom[mi];
                // 牌を集める（鳴いた牌を除く）
                int cnt = 0;
                for (int j = 0; j < 4; j++)
                {
                    int id = game.meldIds[s * 16 + m * 4 + j];
                    if (id < 0 || id == called) continue;
                    tmp[cnt++] = id;
                }
                // 小さい順
                for (int a = 1; a < cnt; a++)
                {
                    int v = tmp[a]; int b = a;
                    while (b > 0 && tmp[b - 1] > v) { tmp[b] = tmp[b - 1]; b--; }
                    tmp[b] = v;
                }
                int total = cnt + (called >= 0 ? 1 : 0);
                int calledPos = -1;
                if (called >= 0)
                {
                    int rel = (from - s + 4) % 4; // 3 上家・2 対面・1 下家
                    if (rel == 3) calledPos = 0;
                    else if (rel == 2) calledPos = 1;
                    else calledPos = total - 1;
                }
                // 右から左へ置くので、並びの最後から
                int src = cnt - 1;
                for (int p = total - 1; p >= 0; p--)
                {
                    int id;
                    bool side = p == calledPos;
                    if (side) id = called;
                    else id = tmp[src--];
                    int cell = CellOf(id);
                    if (type == MjCalls.C_Ankan && (p == 0 || p == total - 1)) cell = CellBack;
                    if (side)
                    {
                        Put(id, s, cx - TH * 0.5f, Felt + TD * 0.5f, HandZ - (TH - P) * 0.5f, R_UpSide, cell);
                        cx -= TH;
                    }
                    else if (cell == CellBack)
                    {
                        Put(id, s, cx - P * 0.5f, Felt + TD * 0.5f, HandZ, R_Down, cell);
                        cx -= P;
                    }
                    else
                    {
                        Put(id, s, cx - P * 0.5f, Felt + TD * 0.5f, HandZ, R_Up, cell);
                        cx -= P;
                    }
                }
                cx -= 0.006f;
            }
        }

        void PlaceWall()
        {
            MjWall w = game.wall;
            int live = w.Remaining();
            if (live < 0) live = 0;
            if (live > 122) live = 122;
            int dead = 14 - w.rinshanUsed;
            if (dead < 0) dead = 0;
            // ドラ表示牌（表）
            int dn = w.doraRevealed;
            for (int i = 0; i < dn && i < 5; i++)
            {
                int id = w.GetDoraIndicator(i);
                int slot = 122 + 2 * (4 - i);
                SlotPut(slot, id, true);
            }
            // 残りの牌（使われていない牌のオブジェクト）を、山の場所に入れる（伏せる。絵は裏）
            int pool = 0;
            for (int slot = 122 - live; slot < 122 + dead; slot++)
            {
                if (slot >= 122 && IsDoraSlot(slot, dn)) continue;
                while (pool < 136 && used[pool]) pool++;
                if (pool >= 136) break;
                SlotPut(slot, pool, false);
            }
        }

        bool IsDoraSlot(int slot, int dn)
        {
            for (int i = 0; i < dn && i < 5; i++) if (slot == 122 + 2 * (4 - i)) return true;
            return false;
        }

        void SlotPut(int slot, int id, bool faceUp)
        {
            // 並び: 親の山の右端から時計回り（席の番号が減る向き）。1 つの列は上段・下段の順
            int side = slot / 34;
            int r = slot % 34;
            int k = 16 - r / 2;
            int lv = 1 - (r % 2);
            int seat = (game.dealer - side + 8) % 4;
            float x = -(WallD + TH * 0.5f) + P * 0.5f + k * P;
            float y = Felt + TD * 0.5f + lv * TD;
            if (faceUp) Put(id, seat, x, y, -WallD, R_Up, CellOf(id));
            else Put(id, seat, x, y, -WallD, R_Down, CellBack);
        }

        /// <summary>置き場所・絵の変わった牌を動かす。動かした牌（と絵を替えた牌）が maxWork 個に達したら止めて、続きは次の呼び出しへ。全部済めば true。</summary>
        bool Apply(int maxWork)
        {
            int moved = 0;
            int work = 0;
            applyPending = false;
            Vector3 c = center.position;
            for (int i = 0; i < 136; i++)
            {
                if (work >= maxWork) { applyPending = true; movedLast = moved; return false; }
                int before = moved;
                bool cellChange = nvis[i] && ncell[i] != lcell[i];
                bool vis = nvis[i];
                if (vis != lvis[i])
                {
                    tileR[i].enabled = vis;
                    lvis[i] = vis;
                }
                if (!vis) continue;
                int s = nseat[i];
                if (s != lseat[i] || nrot[i] != lrot[i] || nx[i] != lx[i] || nz[i] != lz[i] || ny[i] != ly[i])
                {
                    Vector3 pos = c + rightV[s] * nx[i] + fwdV[s] * nz[i] + Vector3.up * ny[i];
                    tileTf[i].SetPositionAndRotation(pos, rots[s * 4 + nrot[i]]);
                    lseat[i] = s; lrot[i] = nrot[i]; lx[i] = nx[i]; lz[i] = nz[i]; ly[i] = ny[i];
                    moved++;
                }
                if (ncell[i] != lcell[i])
                {
                    int cell = ncell[i];
                    if (cell == CellBlank)
                        mpb.SetVector("_MainTex_ST", new Vector4(0.001f, 0.001f, 0.2f, 0.07f)); // アトラスの下端の白い領域（左半分）の 1 点だけを使う
                    else
                        mpb.SetVector("_MainTex_ST", new Vector4(1f, 1f, (cell % 8) * 0.125f, -(cell / 8) * 0.16796875f));
                    tileR[i].SetPropertyBlock(mpb, faceMatIndex);
                    lcell[i] = cell;
                }
                if (moved > before || cellChange) work++;
            }
            movedLast = moved;
            return true;
        }
    }
}
