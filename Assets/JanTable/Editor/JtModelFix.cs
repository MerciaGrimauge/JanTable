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

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace JanTable.EditorTools
{
    /// <summary>
    /// Assets/JanTable/Models/ の FBX を取り込むときの修正（FBX を入れ替えても毎回かかる）。
    /// 1) ちらつき（Z ファイティング）を消す: 別のパーツ（連結成分）の面どうしが、同じ向き・同じ平面で重なっていたら、
    ///    手前に見せたい側の面を PushM（1 mm）だけ前に出す。どちらを出すかはマテリアルの順（MatOrder。数の大きい方が手前）、
    ///    同じなら小さいパーツ（飾りの側）。
    /// 2) ライトマップの UV を作る（ライトをベイクする静的なオブジェクト: 部屋・卓）。
    /// </summary>
    public class JtModelFix : AssetPostprocessor
    {
        const string Dir = "Assets/JanTable/Models/";
        const float PushM = 0.001f, TolM = 0.0005f, MinAreaM2 = 1e-6f;
        // 手前に見せる順（大きい方が手前）。壁 → 床・敷物 → 障子 → 木の部材 → 濃い色の縁・細い部材、イスは枠 → 座面
        static readonly Dictionary<string, int> MatOrder = new Dictionary<string, int>
        {
            { "RoomWall", 0 }, { "RoomFloor", 1 }, { "RoomRug", 1 }, { "RoomShoji", 2 }, { "RoomWood", 3 }, { "RoomDark", 4 },
            { "ChairFrame", 0 }, { "ChairSeat", 1 },
        };
        static readonly HashSet<string> LightmapUv = new HashSet<string> { "Room.fbx", "Table.fbx" };

        public override uint GetVersion() => 8;

        /// <summary>モデルを取り込み直す（-batchmode -executeMethod JanTable.EditorTools.JtModelFix.Reimport）。</summary>
        static bool Diag => JtBuild.GetArg("-fixDiag") == "1";

        public static void Reimport()
        {
            foreach (var f in new[] { "Room.fbx", "Table.fbx", "Chair.fbx" })
                AssetDatabase.ImportAsset(Dir + f, ImportAssetOptions.ForceUpdate);
            EditorApplication.Exit(0);
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Dir)) return;
            var mi = (ModelImporter)assetImporter;
            if (LightmapUv.Contains(System.IO.Path.GetFileName(assetPath)))
            {
                mi.generateSecondaryUV = true;
                mi.secondaryUVPackMargin = 12f; // 既定の 4 では細かい面の多い部屋で UV アイランドが重なる
            }
        }

        void OnPostprocessModel(GameObject g)
        {
            if (!assetPath.StartsWith(Dir) || assetPath.EndsWith("Tile.fbx")) return; // 牌は 1 個ずつの小さな閉じた形で、重なりは無い
            foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<Renderer>();
                if (mf.sharedMesh == null || r == null) continue;
                var names = new string[r.sharedMaterials.Length];
                for (int i = 0; i < names.Length; i++) names[i] = r.sharedMaterials[i] != null ? r.sharedMaterials[i].name : "";
                float s = Mathf.Abs(mf.transform.lossyScale.x);
                if (s < 1e-6f) s = 1f;
                if (Diag) Debug.Log("[JtModelFix] 診断: " + assetPath + " " + mf.name + " の大きさ " + mf.transform.lossyScale + "・境界 " + mf.sharedMesh.bounds);
                int moved = 0, faces = 0;
                Unshare(mf.sharedMesh);
                for (int pass = 0; pass < 6; pass++)
                {
                    int f = Fix(mf.sharedMesh, names, TolM / s, PushM / s, MinAreaM2 / (s * s), pass >= 3, ref moved);
                    faces += f;
                    if (f == 0) break;
                }
                if (faces > 0) Debug.Log("[JtModelFix] " + assetPath + " " + mf.name + ": 重なった面 " + faces + " を前に出した（動かした頂点 " + moved + "）");
            }
        }

        struct Tri { public int a, b, c, sub, isl, reg; public Vector3 n; public float d, area; }

        static long PosKey(Vector3 p, float q) => ((long)Mathf.Round(p.x / q) * 73856093L) ^ ((long)Mathf.Round(p.y / q) * 19349663L) ^ ((long)Mathf.Round(p.z / q) * 83492791L);

        static int Find(int[] p, int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }

        // 1 回分: 重なった面を探して前に出す。前に出した面（パーツ・平面）の数を返す
        // sinkBack: 前に出しても解けなかった重なり（4 回目から）は、奥の面を法線の逆向き（パーツの内側）へ下げる
        static int Fix(Mesh m, string[] mat, float tol, float push, float minArea, bool sinkBack, ref int moved)
        {
            var v = m.vertices;
            float q = tol * 0.05f;
            // 同じ位置の頂点をまとめる（面の向きで頂点が分かれていても、同じパーツとして扱う）
            var weld = new int[v.Length];
            var map = new Dictionary<long, int>();
            for (int i = 0; i < v.Length; i++) { long k = PosKey(v[i], q); if (!map.TryGetValue(k, out int w)) map[k] = w = map.Count; weld[i] = w; }
            // パーツ（連結成分）: 辺（同じ位置の 2 頂点）を共有する三角形のかたまり（点で接するだけの別の部材は分ける）
            var all = new List<Tri>();
            for (int sm = 0; sm < m.subMeshCount; sm++)
            {
                var idx = m.GetTriangles(sm);
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                    var n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                    float ar = n.magnitude * 0.5f;
                    if (ar > 0) n /= ar * 2f;
                    all.Add(new Tri { a = a, b = b, c = c, sub = sm, n = n, d = Vector3.Dot(n, v[a]), area = ar });
                }
            }
            var par = new int[all.Count];
            for (int i = 0; i < par.Length; i++) par[i] = i;
            var edgeOwner = new Dictionary<long, int>();
            for (int i = 0; i < all.Count; i++)
            {
                int[] w3 = { weld[all[i].a], weld[all[i].b], weld[all[i].c] };
                for (int e = 0; e < 3; e++)
                {
                    int x0 = w3[e], x1 = w3[(e + 1) % 3];
                    long ek = x0 < x1 ? ((long)x0 << 32) | (uint)x1 : ((long)x1 << 32) | (uint)x0;
                    if (edgeOwner.TryGetValue(ek, out int o)) par[Find(par, i)] = Find(par, o); else edgeOwner[ek] = i;
                }
            }
            var vertIsl = new int[v.Length];
            for (int i = 0; i < v.Length; i++) vertIsl[i] = -1;
            var tris = new List<Tri>();
            var islArea = new Dictionary<int, float>();
            for (int i = 0; i < all.Count; i++)
            {
                var t = all[i]; t.isl = Find(par, i);
                vertIsl[t.a] = vertIsl[t.b] = vertIsl[t.c] = t.isl;
                islArea[t.isl] = (islArea.TryGetValue(t.isl, out float x) ? x : 0f) + t.area;
                if (t.area >= minArea * 0.01f) tris.Add(t);
            }
            // 同一平面の面のグループ: 辺を共有し、同じ平面にある三角形（前に出す単位。同じパーツの中で重なった 2 つの面も分けられる）
            var par2 = new int[tris.Count];
            for (int i = 0; i < par2.Length; i++) par2[i] = i;
            var edge2 = new Dictionary<long, List<int>>();
            for (int i = 0; i < tris.Count; i++)
            {
                int[] w3 = { weld[tris[i].a], weld[tris[i].b], weld[tris[i].c] };
                for (int e = 0; e < 3; e++)
                {
                    int x0 = w3[e], x1 = w3[(e + 1) % 3];
                    long ek = x0 < x1 ? ((long)x0 << 32) | (uint)x1 : ((long)x1 << 32) | (uint)x0;
                    if (!edge2.TryGetValue(ek, out var l2)) edge2[ek] = l2 = new List<int>();
                    foreach (int o in l2)
                        if (tris[o].sub == tris[i].sub && Vector3.Dot(tris[o].n, tris[i].n) > 0.9995f && Mathf.Abs(tris[o].d - tris[i].d) <= tol
                            && Overlap(v, tris[o], tris[i]) < minArea) // 辺の同じ側に折り重なった三角形は、別の面として扱う
                            par2[Find(par2, i)] = Find(par2, o);
                    l2.Add(i);
                }
            }
            var regArea = new Dictionary<int, float>();
            for (int i = 0; i < tris.Count; i++)
            {
                var t = tris[i]; t.reg = Find(par2, i); tris[i] = t;
                regArea[t.reg] = (regArea.TryGetValue(t.reg, out float x) ? x : 0f) + t.area;
            }
            // 平面ごとに分ける（向きを量子化・距離を幅 tol*4 のバケットに）
            var buckets = new Dictionary<long, List<int>>();
            float dq = tol * 4f;
            Func3 key = (n, d, off) => ((((long)Mathf.Round(n.x * 50f) + 64) * 128 + ((long)Mathf.Round(n.y * 50f) + 64)) * 128 + ((long)Mathf.Round(n.z * 50f) + 64)) * 4000003L + ((long)Mathf.Floor(d / dq) + off);
            for (int i = 0; i < tris.Count; i++)
            {
                long k = key(tris[i].n, tris[i].d, 0);
                if (!buckets.TryGetValue(k, out var l)) buckets[k] = l = new List<int>();
                l.Add(i);
            }
            var pushSet = new HashSet<int>(); // 前に出す同一平面の面のグループ
            var pushList = new List<(int reg, Vector3 n, int other)>();
            foreach (var kv in buckets)
            {
                var own = kv.Value;
                var cand = new List<int>(own);
                if (buckets.TryGetValue(key(tris[own[0]].n, tris[own[0]].d, 1), out var nb)) cand.AddRange(nb);
                for (int i = 0; i < own.Count; i++)
                    for (int j = i + 1; j < cand.Count; j++)
                    {
                        var A = tris[own[i]]; var B = tris[cand[j]];
                        if (A.reg == B.reg) continue;
                        if (Vector3.Dot(A.n, B.n) < 0.9995f) continue;
                        if (Mathf.Abs(Vector3.Dot(A.n, v[B.a]) - A.d) > tol || Mathf.Abs(Vector3.Dot(A.n, v[B.b]) - A.d) > tol || Mathf.Abs(Vector3.Dot(A.n, v[B.c]) - A.d) > tol) continue;
                        if (Overlap(v, A, B) < minArea) continue;
                        int oa = Order(mat, A.sub), ob = Order(mat, B.sub);
                        bool pushA = oa != ob ? oa > ob
                            : A.isl != B.isl ? (islArea[A.isl] != islArea[B.isl] ? islArea[A.isl] < islArea[B.isl] : A.isl > B.isl)
                            : (regArea[A.reg] != regArea[B.reg] ? regArea[A.reg] < regArea[B.reg] : A.reg > B.reg);
                        var P = pushA ? A : B; var Q = pushA ? B : A;
                        if (pushSet.Add(P.reg)) pushList.Add((P.reg, P.n, Q.reg));
                    }
            }
            if (Diag)
            {
                var sb = new System.Text.StringBuilder("[JtModelFix] 診断: 三角形 " + tris.Count + "・部品 " + islArea.Count + "・平面の箱 " + buckets.Count + "・前に出す " + pushList.Count + "・tol " + tol + "\n");
                foreach (var p in pushList) sb.Append("  面 ").Append(p.reg).Append("・向き ").Append(p.n.ToString("F2")).Append("・相手 ").Append(p.other).Append('\n');
                Debug.Log(sb.ToString());
            }
            if (pushList.Count == 0) return 0;
            // 前に出す: その同一平面の面のグループの頂点の位置を、同じパーツの中で同じ位置の頂点ごと（面の向きで分かれた隣の面の頂点も）動かす。
            // ただし相手の面（重なっていた方）だけが使う頂点は動かさない（同じパーツの中の重なりで、相手まで一緒に動かないように）
            var regVerts = new Dictionary<int, HashSet<int>>();
            foreach (var t in tris)
            {
                if (!regVerts.TryGetValue(t.reg, out var hs)) regVerts[t.reg] = hs = new HashSet<int>();
                hs.Add(t.a); hs.Add(t.b); hs.Add(t.c);
            }
            var byWeld = new Dictionary<int, List<int>>();
            for (int i = 0; i < v.Length; i++) { if (!byWeld.TryGetValue(weld[i], out var l3)) byWeld[weld[i]] = l3 = new List<int>(); l3.Add(i); }
            var delta = new Vector3[v.Length];
            var doneDir = new HashSet<long>();
            int MoveRegion(int reg, int oth, Vector3 n)
            {
                var mine = regVerts[reg];
                var other = regVerts[oth];
                int isl = vertIsl[mine.First()], cnt = 0;
                long dirKey = (long)Mathf.Round(n.x * 50f) * 10007 + (long)Mathf.Round(n.y * 50f) * 101 + (long)Mathf.Round(n.z * 50f);
                var otherWeld = new HashSet<int>();
                foreach (int vo in other) otherWeld.Add(weld[vo]);
                foreach (int vi in mine)
                    foreach (int vj in byWeld[weld[vi]])
                    {
                        if (vertIsl[vj] != isl) continue;
                        if (other.Contains(vj) && !mine.Contains(vj)) continue;
                        if (!doneDir.Add((long)vj * 1000003L + dirKey)) continue;
                        delta[vj] += n * push;
                        if (!otherWeld.Contains(weld[vj])) cnt++; // 相手と同じ位置の頂点だけ動いても、重なりは解けない
                    }
                return cnt;
            }
            foreach (var p in pushList)
                if (sinkBack) MoveRegion(p.other, p.reg, -p.n);
                else if (MoveRegion(p.reg, p.other, p.n) == 0) MoveRegion(p.other, p.reg, p.n); // 出す側が動かせなければ相手を出す
            for (int i = 0; i < v.Length; i++) if (delta[i] != Vector3.zero) { v[i] += delta[i]; moved++; }
            m.vertices = v;
            m.RecalculateBounds();
            return pushList.Count;
        }

        delegate long Func3(Vector3 n, float d, long off);

        // マテリアル（サブメッシュ）をまたいで使われている頂点を複製して、マテリアルごとに別の頂点にする
        // （違うマテリアルの面が頂点を共有していると、片方を前に出したときにもう片方も一緒に動いてしまう）
        static void Unshare(Mesh m)
        {
            int n0 = m.vertexCount;
            var owner = new int[n0];
            for (int i = 0; i < n0; i++) owner[i] = -1;
            var extra = new List<int>(); // 複製の元の番号
            var subs = new List<int[]>();
            for (int sm = 0; sm < m.subMeshCount; sm++)
            {
                var idx = m.GetTriangles(sm);
                var remap = new Dictionary<int, int>();
                for (int k = 0; k < idx.Length; k++)
                {
                    int i = idx[k];
                    if (owner[i] == -1) owner[i] = sm;
                    else if (owner[i] != sm)
                    {
                        if (!remap.TryGetValue(i, out int ni)) { ni = n0 + extra.Count; extra.Add(i); remap[i] = ni; }
                        idx[k] = ni;
                    }
                }
                subs.Add(idx);
            }
            if (extra.Count == 0) return;
            var v = new List<Vector3>(); m.GetVertices(v);
            var nr = new List<Vector3>(); m.GetNormals(nr);
            var tg = new List<Vector4>(); m.GetTangents(tg);
            var col = new List<Color>(); m.GetColors(col);
            var uvs = new List<Vector2>[4];
            for (int c = 0; c < 4; c++) { uvs[c] = new List<Vector2>(); m.GetUVs(c, uvs[c]); }
            foreach (int i in extra)
            {
                v.Add(v[i]);
                if (nr.Count > 0) nr.Add(nr[i]);
                if (tg.Count > 0) tg.Add(tg[i]);
                if (col.Count > 0) col.Add(col[i]);
                for (int c = 0; c < 4; c++) if (uvs[c].Count > 0) uvs[c].Add(uvs[c][i]);
            }
            if (v.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            if (nr.Count == v.Count) m.SetNormals(nr);
            if (tg.Count == v.Count) m.SetTangents(tg);
            if (col.Count == v.Count) m.SetColors(col);
            for (int c = 0; c < 4; c++) if (uvs[c].Count == v.Count) m.SetUVs(c, uvs[c]);
            for (int sm = 0; sm < subs.Count; sm++) m.SetTriangles(subs[sm], sm, false);
            m.RecalculateBounds();
        }

        static int Order(string[] mat, int sub) => sub < mat.Length && MatOrder.TryGetValue(mat[sub], out int o) ? o : 0;

        static float Overlap(Vector3[] v, Tri A, Tri B)
        {
            Vector3 a0 = v[A.a], u = (v[A.b] - a0).normalized, w = Vector3.Cross(A.n, u);
            System.Func<Vector3, Vector2> P = p => new Vector2(Vector3.Dot(p - a0, u), Vector3.Dot(p - a0, w));
            var poly = new List<Vector2> { P(v[A.a]), P(v[A.b]), P(v[A.c]) };
            var clip = new[] { P(v[B.a]), P(v[B.b]), P(v[B.c]) };
            float sgn = Cr(clip[1] - clip[0], clip[2] - clip[0]) >= 0 ? 1f : -1f;
            for (int e = 0; e < 3 && poly.Count > 0; e++)
            {
                Vector2 p0 = clip[e], p1 = clip[(e + 1) % 3];
                var outp = new List<Vector2>();
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 c = poly[i], d = poly[(i + 1) % poly.Count];
                    float sc = sgn * Cr(p1 - p0, c - p0), sd = sgn * Cr(p1 - p0, d - p0);
                    if (sc >= 0) outp.Add(c);
                    if ((sc >= 0) != (sd >= 0)) outp.Add(c + (d - c) * (sc / (sc - sd)));
                }
                poly = outp;
            }
            float area = 0;
            for (int i = 0; i < poly.Count; i++) area += Cr(poly[i], poly[(i + 1) % poly.Count]);
            return Mathf.Abs(area) * 0.5f;
        }

        static float Cr(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
