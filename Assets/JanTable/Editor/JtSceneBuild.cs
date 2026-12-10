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

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.Udon;

namespace JanTable.EditorTools
{
    /// <summary>
    /// ワールドのシーン Assets/JanTable/Scenes/JanTable.unity を組み立てる（-batchmode -executeMethod JanTable.EditorTools.JtSceneBuild.Build）。
    /// Scripts 以下の UdonSharpBehaviour のプログラムアセットを作ってコンパイルし、成功したらシーンを作る。
    /// 終了コード: 0 成功 / 1 例外 / 2 UdonSharp のエラー。結果は -buildOut のファイルへ。
    /// プログラムアセットを作った直後の初回は「outdated script version」の例外になることがある。そのときはもう一度回す。
    /// </summary>
    public static class JtSceneBuild
    {
        public const string ScenePath = "Assets/JanTable/Scenes/JanTable.unity";
        private const string ScriptRoot = "Assets/JanTable/Scripts";
        private const string MatDir = "Assets/JanTable/Materials";
        private const string ModelDir = "Assets/JanTable/Models/";
        private const string FontPath = "Assets/JanTable/Fonts/NotoSansJP-Regular.otf";
        private const string FontBoldPath = "Assets/JanTable/Fonts/NotoSansJP-Bold.otf";
        private const string WorldPrefab = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";

        private static readonly StringBuilder Log = new StringBuilder();
        private static Font font, fontBold;
        private static Texture2D atlas;
        private static Text panelScoresText;
        private static Text legendTextC;
        private static JtMode modeC;
        private static Sprite bubbleSprite;
        private static readonly List<UdonSharpBehaviour> All = new List<UdonSharpBehaviour>();

        /// <summary>batchmode 用。結果を -buildOut のファイルへ書き、エディタを終える。</summary>
        public static void Build()
        {
            int code = BuildCore();
            string outPath = JtBuild.GetArg("-buildOut");
            if (!string.IsNullOrEmpty(outPath)) File.WriteAllText(outPath, Log.ToString(), new UTF8Encoding(false));
            EditorApplication.Exit(code);
        }

        /// <summary>エディタのメニュー用。結果をダイアログに出す（エディタは終えない）。</summary>
        [MenuItem("JanTable/2. シーンを組み立てる", false, 2)]
        public static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            int code = BuildCore();
            Debug.Log("[JanTable] " + Log);
            if (code == 0) EditorSceneManager.OpenScene(ScenePath);
            EditorUtility.DisplayDialog("JanTable", (code == 0 ? "シーンを組み立てました: " + ScenePath + "\n\n" : "組み立てでエラーが出ました。Console を見てください。\n\n") + Log, "OK");
        }

        /// <summary>コンパイルしてシーンを作る。戻り値は 0 成功 / 1 例外 / 2 UdonSharp のエラー。</summary>
        public static int BuildCore()
        {
            int code = 0;
            Log.Length = 0;
            Application.LogCallback onLog = (c, s, t) =>
            {
                if (t == LogType.Error || t == LogType.Exception) Log.Append("[エラー] ").Append(c).Append('\n');
            };
            Application.logMessageReceived += onLog;
            try
            {
                if (!Compile()) code = 2;
                else BuildScene();
            }
            catch (Exception e) { Log.Append("[例外] ").Append(e).Append('\n'); code = 1; }
            finally { Application.logMessageReceived -= onLog; }
            return code;
        }

        private static bool Compile()
        {
            int created = 0, total = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:MonoScript", new[] { ScriptRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                // .cs には触らない。プログラムアセットが無いスクリプト（新しく足されたスクリプト）の分だけ作る
                var ms = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                var cls = ms != null ? ms.GetClass() : null;
                if (cls == null || !cls.IsSubclassOf(typeof(UdonSharpBehaviour))) continue;
                total++;
                string asset = Path.ChangeExtension(path, ".asset");
                if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(asset) != null) continue;
                var p = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                p.sourceCsScript = ms;
                AssetDatabase.CreateAsset(p, asset);
                created++;
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Log.Append("UdonSharpBehaviour: ").Append(total).Append(" 件（プログラムアセットを新しく作った物 ").Append(created).Append(" 件）\n");
            typeof(UdonSharpProgramAsset).GetMethod("ClearProgramAssetCache", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
            UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions());
            if (UdonSharpProgramAsset.AnyUdonSharpScriptHasError()) { Log.Append("結果: UdonSharp のコンパイルエラーあり\n"); return false; }
            Log.Append("結果: UdonSharp のコンパイル成功\n");
            return true;
        }

        private static T Add<T>(GameObject go) where T : UdonSharpBehaviour
        {
            var c = go.AddUdonSharpComponent<T>();
            All.Add(c);
            return c;
        }
        private static T Add<T>(string name, Transform parent) where T : UdonSharpBehaviour
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return Add<T>(go);
        }

        // ---------------------------------------------------------------- マテリアル
        private static Material Mat(string name, Color color, Texture tex)
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/JanTable", "Materials");
            string p = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null)
            {
                m = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(m, p);
            }
            m.color = color;
            m.mainTexture = tex;
            m.SetFloat("_Glossiness", 0.35f);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Dictionary<string, Material> mats;

        private static void MakeMaterials()
        {
            mats = new Dictionary<string, Material>();
            mats["TileFace"] = Mat("TileFace", Color.white, atlas);
            mats["TileBody"] = Mat("TileBody", Color.white, atlas);
            mats["TableFelt"] = Mat("TableFelt", new Color(0.07f, 0.36f, 0.22f), null);
            mats["TableRim"] = Mat("TableRim", new Color(0.28f, 0.17f, 0.09f), null);
            mats["TableBody"] = Mat("TableBody", new Color(0.20f, 0.13f, 0.08f), null);
            mats["TableConsole"] = Mat("TableConsole", new Color(0.12f, 0.12f, 0.13f), null);
            mats["TableDisplay"] = Mat("TableDisplay", new Color(0.04f, 0.05f, 0.06f), null);
            mats["ChairFrame"] = Mat("ChairFrame", new Color(0.30f, 0.20f, 0.12f), null);
            mats["ChairSeat"] = Mat("ChairSeat", new Color(0.55f, 0.12f, 0.12f), null);
            mats["Floor"] = Mat("Floor", new Color(0.55f, 0.52f, 0.48f), null);
            mats["Wall"] = Mat("RoomWall", new Color(0.82f, 0.80f, 0.74f), null);
            mats["RiichiStick"] = Mat("RiichiStick", new Color(0.97f, 0.97f, 0.95f), null);
            mats["RiichiDot"] = Mat("RiichiDot", new Color(0.85f, 0.1f, 0.1f), null);
            mats["TurnMark"] = Mat("TurnMark", new Color(1f, 0.85f, 0.2f), null);
            mats["TurnMark"].EnableKeyword("_EMISSION");
            mats["TurnMark"].SetColor("_EmissionColor", new Color(1f, 0.75f, 0.1f) * 1.5f);
            // 対象の捨て牌の下の光（ボタンの牌の画像の橙の枠（actFrame）の (1, 0.45, 0.05) と同じ色）
            mats["RespGlow"] = Mat("RespGlow", new Color(1f, 0.45f, 0.05f), null);
            mats["RespGlow"].EnableKeyword("_EMISSION");
            mats["RespGlow"].SetColor("_EmissionColor", new Color(1f, 0.45f, 0.05f) * 1.6f);
            // 部屋（Room.fbx のマテリアルの名前。色だけ）
            mats["RoomFloor"] = Mat("RoomFloor", new Color(0.50f, 0.36f, 0.22f), null);
            mats["RoomWall"] = Mat("RoomWall", new Color(0.86f, 0.83f, 0.75f), null);
            mats["RoomWood"] = Mat("RoomWood", new Color(0.36f, 0.24f, 0.14f), null);
            mats["RoomCeiling"] = Mat("RoomCeiling", new Color(0.80f, 0.74f, 0.62f), null);
            mats["RoomShoji"] = Mat("RoomShoji", new Color(0.95f, 0.93f, 0.86f), null);
            mats["RoomShoji"].EnableKeyword("_EMISSION");
            mats["RoomShoji"].SetColor("_EmissionColor", new Color(0.95f, 0.92f, 0.82f) * 0.35f);
            mats["RoomRug"] = Mat("RoomRug", new Color(0.45f, 0.18f, 0.16f), null);
            mats["RoomLampShade"] = Mat("RoomLampShade", new Color(1f, 0.92f, 0.75f), null);
            mats["RoomLampShade"].EnableKeyword("_EMISSION");
            mats["RoomLampShade"].SetColor("_EmissionColor", new Color(1f, 0.85f, 0.6f) * 1.2f);
            mats["RoomDark"] = Mat("RoomDark", new Color(0.12f, 0.10f, 0.09f), null);
            foreach (var k in new[] { "RoomFloor", "RoomWall", "RoomWood", "RoomCeiling", "RoomShoji", "RoomRug", "RoomLampShade", "RoomDark" })
                mats[k].SetFloat("_Glossiness", 0.15f);
        }

        // 吹き出しの角の丸い形（白、角の半径 24 px）を Materials に PNG で作り、スプライト（9 スライス）として読み込む
        private static Sprite RoundSprite()
        {
            string p = MatDir + "/BubbleRound.png";
            if (AssetDatabase.LoadAssetAtPath<Sprite>(p) == null)
            {
                int n = 64, rad = 24;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float cx = Mathf.Clamp(x + 0.5f, rad, n - rad), cy = Mathf.Clamp(y + 0.5f, rad, n - rad);
                        float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                        float a = Mathf.Clamp01(rad - d + 0.5f);
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                tex.Apply();
                File.WriteAllBytes(Path.Combine(Application.dataPath, "JanTable/Materials/BubbleRound.png"), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(p);
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spriteBorder = new Vector4(rad, rad, rad, rad);
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(p);
        }

        private static void ApplyMats(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var sm = r.sharedMaterials;
                for (int i = 0; i < sm.Length; i++)
                {
                    if (sm[i] == null) continue;
                    foreach (var kv in mats)
                        if (sm[i].name.StartsWith(kv.Key)) { sm[i] = kv.Value; break; }
                }
                r.sharedMaterials = sm;
            }
        }

        private static GameObject Model(string file, string name, Transform parent, Vector3 pos, Quaternion rot)
        {
            var wrap = new GameObject(name);
            wrap.transform.SetParent(parent, false);
            wrap.transform.SetPositionAndRotation(pos, rot);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + file);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetParent(wrap.transform, false);
            ApplyMats(inst);
            return wrap;
        }

        private static int CountTris(GameObject go)
        {
            int n = 0;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) n += mf.sharedMesh.triangles.Length / 3;
            return n;
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), name); if (r != null) return r; }
            return null;
        }

        private static AudioClip Clip(string file)
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/JanTable/Audio/" + file);
            if (c == null) Log.Append("[注意] 効果音が読めない: ").Append(file).Append('\n');
            return c;
        }

        // ---------------------------------------------------------------- UI
        private static GameObject Canvas(string name, Transform parent, Vector2 size, float scale, bool interactive)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 0;
            go.transform.SetParent(parent, false);
            var cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * scale;
            if (interactive)
            {
                go.AddComponent<GraphicRaycaster>();
                go.AddComponent<VRC.SDK3.Components.VRCUiShape>();
                var bc = go.GetComponent<BoxCollider>();
                if (bc == null) bc = go.AddComponent<BoxCollider>();
                bc.size = new Vector3(size.x, size.y, 2f);
                bc.isTrigger = true;
            }
            return go;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 0;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        // ---- UI の色（平らで半透明の暗いパネル）
        // 暗い色は全部を紺がかった 1 系統にし、濃さだけで分ける
        static readonly Color UiPanel = new Color(0.09f, 0.11f, 0.15f, 0.80f);      // パネル（卓と人が透ける）
        static readonly Color UiHeader = new Color(0.20f, 0.23f, 0.30f, 1f);        // ヘッダー（本文の地と見分ける。ガイドブックのヘッダー・開始前のパネルの見出し）
        static readonly Color UiPanelSolid = new Color(0.09f, 0.11f, 0.15f, 1f); // 奥が透けては困るパネル（結果のパネル・ガイドブック・カットイン・開始前のパネル）
        // 文字や牌の後ろのパネルが透けて奥のオブジェクトと混ざらないよう、バー・ネームプレート・手牌の後ろは不透明。背景の大きなパネル（UiPanel）だけ半透明
        static readonly Color UiBand = new Color(0.12f, 0.14f, 0.18f, 1f);          // バー・ネームプレート
        static readonly Color UiBtn = new Color(0.34f, 0.40f, 0.52f, 0.98f);        // ふつうのボタン（パネルとの差が分かる明るさ）
        static readonly Color UiBubble = new Color(0.17f, 0.19f, 0.25f, 0.96f);     // 吹き出し（奥の暗い壁と同化しないよう少し明るく・縁取り）
        static readonly Color UiAccent = new Color(1.00f, 0.76f, 0.28f, 1f);        // 主な操作（琥珀）
        static readonly Color UiAccent2 = new Color(0.95f, 0.38f, 0.33f, 1f);       // 閉じる・上がり（サンゴ）
        static readonly Color UiText = new Color(0.95f, 0.96f, 0.97f, 1f);
        static readonly Color UiTextSub = new Color(0.72f, 0.75f, 0.80f, 1f);
        // 角を丸めるパネルとボタン（牌の画像・枠・ドラの印・吹き出しのしっぽ・カットインの線は丸めない）
        static readonly string[] UiRoundNames = { "Back", "Spine", "HandBack", "ScoreBand", "Head", "StatusBack", "Result", "IdleBack", "LineupBack", "NamesBack", "Plate", "Bubble", "Prev", "Next", "Close", "GuideButton", "GuideBookButton", "Act_", "StartButton", "Lineup_", "NextButton", "ModeBack", "ModeButton" };

        // 3D のオブジェクト（人の頭・カットインのパネル）より常に手前に描く UI のマテリアル（UI/Default の unity_GUIZTestMode を Always に）。
        // パネルの文字が 3D のオブジェクトの後ろに回って切れるのを防ぐ
        private static Material overlayMat;
        private static void ApplyOverlay(Transform root)
        {
            if (overlayMat == null)
            {
                string p = MatDir + "/UiOverlay.mat";
                overlayMat = AssetDatabase.LoadAssetAtPath<Material>(p);
                // UI/Default の unity_GUIZTestMode は Canvas の側で上書きされ、Always にしても 3D のオブジェクトに隠れるので、
                // 深度テストを Always に固定した自作のシェーダー（Assets/JanTable/Shaders/UIOverlay.shader）
                var sh = Shader.Find("JanTable/UIOverlay");
                if (sh == null) { Log.Append("[注意] JanTable/UIOverlay が無い。UI/Default にする\n"); sh = Shader.Find("UI/Default"); }
                if (overlayMat == null) { overlayMat = new Material(sh); AssetDatabase.CreateAsset(overlayMat, p); }
                overlayMat.shader = sh;
                overlayMat.renderQueue = 4000;
                EditorUtility.SetDirty(overlayMat);
            }
            foreach (var g in root.GetComponentsInChildren<Graphic>(true)) g.material = overlayMat;
        }

        private static Image Img(string name, Transform parent, Vector2 pos, Vector2 size, Color c)
        {
            var img = Rect(name, parent, pos, size).gameObject.AddComponent<Image>();
            img.color = c;
            bool round = false;
            foreach (var rn in UiRoundNames) if (name == rn || (rn.EndsWith("_") && name.StartsWith(rn))) round = true;
            if (round && bubbleSprite != null)
            {
                img.sprite = bubbleSprite; img.type = Image.Type.Sliced;
                // 角の半径: 小さい物ほど小さく（BubbleRound.png の 24 px を基準に倍率で）
                float m = Mathf.Min(size.x, size.y);
                img.pixelsPerUnitMultiplier = m < 80f ? 2.4f : (m < 200f ? 1.6f : 1.2f);
            }
            return img;
        }

        private static Text Txt(string name, Transform parent, Vector2 pos, Vector2 size, int fs, TextAnchor al, Color c, bool bold = false)
        {
            var t = Rect(name, parent, pos, size).gameObject.AddComponent<Text>();
            t.font = bold ? fontBold : font;
            t.fontSize = fs;
            t.alignment = al;
            t.color = c;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = "";
            return t;
        }

        private static Button Btn(string name, Transform parent, Vector2 pos, Vector2 size, Color c, UdonBehaviour target, string ev)
        {
            var img = Img(name, parent, pos, size, c);
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            cb.highlightedColor = new Color(1f, 1f, 0.8f, 1f);
            b.colors = cb;
            UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(target.SendCustomEvent), ev);
            return b;
        }

        private static UdonBehaviour UB(UdonSharpBehaviour b) => UdonSharpEditorUtility.GetBackingUdonBehaviour(b);

        // ---------------------------------------------------------------- シーン


        private static Vector3 SeatPos(int s, Vector3 local) => Quaternion.Euler(0, -s * 90f, 0) * local;
        private static Quaternion SeatRot(int s) => Quaternion.Euler(0, -s * 90f, 0);

        // 組み立てに要るファイル。[0] パス・[1] 無いときの案内
        private static readonly string[][] RequiredInputs =
        {
            new[] { ModelDir + "Room.fbx", "リポジトリに含まれている（無ければ clone し直す）" },
            new[] { ModelDir + "Table.fbx", "リポジトリに含まれている（無ければ clone し直す）" },
            new[] { ModelDir + "Chair.fbx", "リポジトリに含まれている（無ければ clone し直す）" },
            new[] { ModelDir + "Tile.fbx", "リポジトリに含まれている（無ければ clone し直す）" },
            new[] { ModelDir + "TileAtlas.png", "リポジトリに含まれている（無ければ clone し直す）" },
            new[] { FontPath, "Noto Sans JP（SIL Open Font License）の Regular を自分で入手して置く" },
            new[] { FontBoldPath, "Noto Sans JP（SIL Open Font License）の Bold を自分で入手して置く" },
            new[] { "Assets/JanTable/Audio/tile_click_1.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/tile_click_2.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/tile_click_3.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/tile_shuffle.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/riichi_chime.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/agari_fanfare.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
            new[] { "Assets/JanTable/Audio/turn_ping.wav", "リポジトリに含まれている（Tools/sfx/synth_sfx.py でも作り直せる）" },
        };

        /// <summary>組み立てに要るファイルがそろっているかを確かめ、無ければ何が無いかと作り方を書いて止める（例外）。</summary>
        private static void CheckInputs()
        {
            var miss = new StringBuilder();
            foreach (var r in RequiredInputs)
            {
                string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), r[0]);
                if (!File.Exists(full)) miss.Append("  ").Append(r[0]).Append(" … ").Append(r[1]).Append('\n');
            }
            if (miss.Length == 0) return;
            string msg = "組み立てに要るファイルがありません。次のファイルを作ってから、もう一度回してください。\n" + miss;
            Log.Append("[エラー] ").Append(msg);
            throw new FileNotFoundException(msg);
        }

        private static void BuildScene()
        {
            All.Clear();
            CheckInputs();
            AssetDatabase.ImportAsset(FontPath);
            AssetDatabase.ImportAsset(FontBoldPath);
            font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            fontBold = AssetDatabase.LoadAssetAtPath<Font>(FontBoldPath);
            if (font == null) { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); Log.Append("[注意] Noto Sans JP が読めないので組み込みのフォント\n"); }
            if (fontBold == null) fontBold = font;
            atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(ModelDir + "TileAtlas.png");
            MakeMaterials();
            bubbleSprite = RoundSprite();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var wp = AssetDatabase.LoadAssetAtPath<GameObject>(WorldPrefab);
            var world = (GameObject)PrefabUtility.InstantiatePrefab(wp);
            world.transform.SetPositionAndRotation(new Vector3(0, 0, -1.6f), Quaternion.identity);

            // 部屋（Room.fbx を原点に）・照明・当たり判定（docs/models.md の「Room.fbx」）
            // Quest も考えて、リアルタイムの光は 2 つだけ（影は卓の上の 1 つだけ）。部屋は影を落とさない（天井が外の光を遮らないように）
            var room = Model("Room.fbx", "Room", null, Vector3.zero, Quaternion.identity);
            foreach (var col in room.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
            foreach (var r in room.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = true;
            }
            foreach (var tr in room.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(tr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ContributeGI);
            // 光はベイク: 部屋と卓はライトマップ、動くオブジェクト（牌・人）はライトプローブ。平行光源は Mixed（Subtractive）で、
            // 動くオブジェクトの光と影だけリアルタイムに残す。卓の上の点光源は Baked（リアルタイムのままでは、範囲の全部のオブジェクトにもう 1 回の描画がかかる）
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.55f;
            light.color = new Color(1f, 0.97f, 0.92f);
            light.shadows = LightShadows.Soft;
            light.lightmapBakeType = LightmapBakeType.Mixed;
            light.shadowStrength = 0.6f;
            lightGo.transform.rotation = Quaternion.Euler(62f, -30f, 0f);
            // 既定の影の距離 75 m は部屋（7.2 m 四方）に対して広く、影の解像度が足りない（髪や服にまだらの影が出る）。12 m に縮める（全部の品質レベル）。
            // 法線バイアス（normal bias）も上げて、髪の房の細かい影の縞を減らす
            light.shadowNormalBias = 0.6f;
            // 影の距離（QualitySettings）は VRChat ではクライアントの設定になることがあるので、ライトの設定（ワールドと一緒に運ばれる）でも影の解像度を上げる
            light.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
            int ql = QualitySettings.GetQualityLevel();
            for (int qi = 0; qi < QualitySettings.names.Length; qi++) { QualitySettings.SetQualityLevel(qi, false); QualitySettings.shadowDistance = 12f; }
            QualitySettings.SetQualityLevel(ql, false);
            // 卓の真上の照明の器具（下端 1.95 m）のすぐ下の光（暖色。影なし）
            var lamp = new GameObject("TableLamp").AddComponent<Light>();
            lamp.type = LightType.Point; lamp.range = 4.5f; lamp.intensity = 1.1f;
            lamp.color = new Color(1f, 0.9f, 0.75f);
            lamp.shadows = LightShadows.Soft; // ベイクの影（卓の下・イスの影）。リアルタイムの重さにはならない
            lamp.lightmapBakeType = LightmapBakeType.Baked;
            lamp.transform.position = new Vector3(0, 1.9f, 0);
            // 補助光（ベイクだけ・影なし）: ベイクでは単色の環境光が壁と天井に遮られ、平行光源の当たらない側の壁が暗くなる。
            // 平行光源と反対の向きから弱く当てて補う
            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.type = LightType.Directional; fill.intensity = FillIntensity; fill.color = new Color(0.95f, 0.95f, 1f);
            fill.shadows = LightShadows.None; fill.lightmapBakeType = LightmapBakeType.Baked;
            fill.transform.rotation = Quaternion.Euler(35f, 150f, 0f);
            // 下から上へ向けた補助光（ベイクだけ・影なし）: 天井の端と照明の笠の下の面が黒に近くならないよう、環境光の代わりに当てる
            var fillUp = new GameObject("FillLightUp").AddComponent<Light>();
            fillUp.type = LightType.Directional; fillUp.intensity = FillIntensity * 0.7f; fillUp.color = new Color(1f, 0.95f, 0.88f);
            fillUp.shadows = LightShadows.None; fillUp.lightmapBakeType = LightmapBakeType.Baked;
            fillUp.transform.rotation = Quaternion.Euler(-60f, 20f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.40f, 0.38f);
            // 当たり判定: 床と壁 4 枚と天井（箱。メッシュのコライダーにしない）
            var roomCol = new GameObject("RoomColliders").transform;
            var fc = new GameObject("FloorCollider").AddComponent<BoxCollider>();
            fc.transform.SetParent(roomCol, false);
            fc.center = new Vector3(0, -0.05f, 0); fc.size = new Vector3(7.2f, 0.1f, 7.2f);
            var cc0 = new GameObject("CeilingCollider").AddComponent<BoxCollider>();
            cc0.transform.SetParent(roomCol, false);
            cc0.center = new Vector3(0, 2.65f, 0); cc0.size = new Vector3(7.2f, 0.1f, 7.2f);
            for (int i = 0; i < 4; i++)
            {
                var wc = new GameObject("WallCollider_" + i).AddComponent<BoxCollider>();
                wc.transform.SetParent(roomCol, false);
                wc.transform.rotation = SeatRot(i);
                wc.center = new Vector3(0, 1.3f, -3.55f);
                wc.size = new Vector3(7.2f, 2.6f, 0.1f);
                wc.transform.position = Vector3.zero;
            }
            Log.Append("部屋: Room.fbx の三角形 ").Append(CountTris(room)).Append("・マテリアル ");
            foreach (var r in room.GetComponentsInChildren<Renderer>(true)) foreach (var m in r.sharedMaterials) Log.Append(m != null ? m.name : "null").Append(' ');
            Log.Append('\n');

            var tableRoot = new GameObject("MahjongTable").transform;
            var tableModel = Model("Table.fbx", "TableModel", tableRoot, Vector3.zero, Quaternion.identity);
            // 卓はライトマップに入れず、ライトプローブで照らす（ライトマップではフェルトに継ぎ目の段差が出て、枠が黒く沈むため）
            foreach (var tr in tableModel.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(tr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
            var tableCol = new GameObject("TableCollider").AddComponent<BoxCollider>();
            tableCol.transform.SetParent(tableRoot, false);
            tableCol.center = new Vector3(0, 0.36f, 0); tableCol.size = new Vector3(0.88f, 0.72f, 0.88f);

            // 進行
            var logic = new GameObject("Logic").transform;
            var agari = Add<MjAgari>("MjAgari", logic);
            var yaku = Add<MjYaku>("MjYaku", logic); yaku.agari = agari;
            var calls = Add<MjCalls>("MjCalls", logic); calls.agari = agari;
            var wall = Add<MjWall>("MjWall", logic);
            var game = Add<MjGame>("MjGame", logic);
            game.wall = wall; game.agari = agari; game.yaku = yaku; game.calls = calls; game.autoProceed = false;

            var textC = Add<MjText>("MjText", logic);
            var table = Add<MjTable>("MjTable", tableRoot);
            var input = Add<MjTableInput>("MjTableInput", tableRoot);
            input.game = game; input.table = table;
            var tview = Add<MjTileView>("MjTileView", tableRoot);
            var panel = Add<MjPanel>("MjPanel", tableRoot);
            var hud = Add<MjHud>("MjHud", tableRoot);
            table.game = game; table.input = input; table.tiles = tview; table.panel = panel; table.hud = hud; table.text = textC;
            // 表示用の判定（MjGame の物とは別の Rules の 1 組。上がれない理由・役なし注意）
            var hAgari = Add<MjAgari>("MjAgari_Hint", logic);
            var hYaku = Add<MjYaku>("MjYaku_Hint", logic); hYaku.agari = hAgari;
            var hCalls = Add<MjCalls>("MjCalls_Hint", logic); hCalls.agari = hAgari;
            var hint = Add<MjHint>("MjHint", tableRoot);
            hint.game = game; hint.agari = hAgari; hint.yaku = hYaku; hint.calls = hCalls;
            table.hint = hint; panel.hint = hint;
            // 効果音（3D。卓の中央から。音量は控えめ）
            var sfxGo = new GameObject("TableSfx");
            sfxGo.transform.SetParent(tableRoot, false);
            sfxGo.transform.localPosition = new Vector3(0, 0.8f, 0);
            var src = sfxGo.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 0.8f;
            src.maxDistance = 8f;
            src.volume = 0.6f;
            src.dopplerLevel = 0f;
            table.sfx = src;
            table.clipClick = new[] { Clip("tile_click_1.wav"), Clip("tile_click_2.wav"), Clip("tile_click_3.wav") };
            table.clipShuffle = Clip("tile_shuffle.wav");
            table.clipRiichi = Clip("riichi_chime.wav");
            table.clipAgari = Clip("agari_fanfare.wav");
            table.clipTurn = Clip("turn_ping.wav");

            // 同期（Scripts/Net/README.md）: 卓 1・席 4・チャンク（NetLogChunk）はそれぞれ別の GameObject、JtNetApi は 1 つ
            var netRoot = new GameObject("Net").transform;
            var api = Add<JtNetApi>("JtNetApi", netRoot);
            var net = Add<NetTable>("NetTable", netRoot);
            var nseats = new NetSeat[4];
            for (int s = 0; s < 4; s++)
            {
                nseats[s] = Add<NetSeat>("NetSeat_" + s, netRoot);
                nseats[s].table = net; nseats[s].api = api; nseats[s].seatIndex = s;
            }
            // チャンク 48 個（ChunkSize 128 × 49 = 6,272 件）。一荘戦の記録（rec）が収まる数
            var chunks = new NetLogChunk[48];
            for (int k = 0; k < chunks.Length; k++)
            {
                chunks[k] = Add<NetLogChunk>("NetLogChunk_" + k, netRoot);
                chunks[k].table = net;
            }
            net.game = game; net.seats = nseats; net.chunks = chunks; net.api = api;
            // 開始のリクエスト（卓の Owner でない人の「始める」。別の GameObject に 1 つ）
            var sreq = Add<NetStartRequest>("NetStartRequest", netRoot);
            sreq.api = api;
            net.startRequest = sreq;
            table.net = net; input.net = net;

            // 牌 136 個
            var tilesRoot = new GameObject("Tiles").transform;
            tilesRoot.SetParent(tableRoot, false);
            var tTf = new Transform[136]; var tR = new MeshRenderer[136];
            for (int i = 0; i < 136; i++)
            {
                var w = Model("Tile.fbx", "Tile_" + i, tilesRoot, new Vector3(0, -1, 0), Quaternion.identity);
                foreach (var col in w.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
                tTf[i] = w.transform;
                tR[i] = w.GetComponentInChildren<MeshRenderer>();
                // 牌は影を落とさない（136 個の影の描画が重いため）
                tR[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // TileFace のマテリアルの番号（MaterialPropertyBlock の番号）。今の FBX では 1（下で名前から調べる）
                if (i == 0)
                {
                    var sm = tR[i].sharedMaterials;
                    Log.Append("Tile のマテリアル: ");
                    foreach (var m in sm) Log.Append(m != null ? m.name : "null").Append(' ');
                    Log.Append(" / 子の回転 ").Append(w.transform.GetChild(0).localEulerAngles).Append('\n');
                    for (int k = 0; k < sm.Length; k++) if (sm[k] == mats["TileFace"]) tview.faceMatIndex = k;
                    Log.Append("TileFace の番号: ").Append(tview.faceMatIndex).Append('\n');
                }
            }
            var centerGo = new GameObject("TableCenter").transform;
            centerGo.SetParent(tableRoot, false);
            tview.game = game; tview.center = centerGo; tview.tileTf = tTf; tview.tileR = tR;
            // 直前の捨て牌の印（黄色の小さな菱形を浮かべる）
            var mk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mk.name = "LastDiscardMark";
            UnityEngine.Object.DestroyImmediate(mk.GetComponent<Collider>());
            mk.transform.SetParent(tableRoot, false);
            mk.transform.localScale = new Vector3(0.009f, 0.009f, 0.009f);
            mk.transform.rotation = Quaternion.Euler(45f, 0, 45f);
            mk.GetComponent<Renderer>().sharedMaterial = mats["TurnMark"];
            mk.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mk.SetActive(false);
            tview.lastMark = mk.transform;
            // 対象の捨て牌の下の橙の光（牌より少し大きい薄い板。牌の回転に合わせる）
            var glow = GameObject.CreatePrimitive(PrimitiveType.Cube);
            glow.name = "RespGlow";
            UnityEngine.Object.DestroyImmediate(glow.GetComponent<Collider>());
            glow.transform.SetParent(tableRoot, false);
            glow.transform.localScale = new Vector3(0.034f, 0.043f, 0.0015f);
            glow.GetComponent<Renderer>().sharedMaterial = mats["RespGlow"];
            glow.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glow.SetActive(false);
            tview.respGlow = glow.transform;
            // ドラ表示牌の横の小さな「ドラ」の印（文は足さない）
            var dl = new GameObject("DoraLabel").transform;
            dl.SetParent(tableRoot, false);
            // ラベルは「ドラ表示」（ドラそのものは手牌とボタンの牌の印で示す）
            // 山の上の、伏せた牌 2 枚分（53 mm）に収まる長さ（MjTileView.PlaceDoraLabel）で、読める大きさにする
            var dlc = Canvas("DoraCanvas", dl, new Vector2(76, 26), 0.0007f, false);
            Img("Back", dlc.transform, Vector2.zero, new Vector2(76, 26), new Color(0.75f, 0.1f, 0.1f, 0.9f)).raycastTarget = false;
            var dlt = Txt("Text", dlc.transform, Vector2.zero, new Vector2(76, 26), 18, TextAnchor.MiddleCenter, Color.white, true);
            dlt.text = MjText.LabelDora;
            dlt.horizontalOverflow = HorizontalWrapMode.Overflow;
            dl.gameObject.SetActive(false);
            tview.doraLabel = dl;

            // 椅子と席
            var seats = new MjSeat[4];
            var anchors = new Transform[4];
            var turnMarks = new GameObject[4];
            for (int s = 0; s < 4; s++)
            {
                var chair = Model("Chair.fbx", "Chair_" + s, tableRoot, SeatPos(s, new Vector3(0, 0, -0.70f)), SeatRot(s));
                // Chair.fbx（取り込んだまま）は背もたれが +Z 側にあるので、モデルだけ 180° 回す
                chair.transform.GetChild(0).localRotation = Quaternion.Euler(0, 180f, 0) * chair.transform.GetChild(0).localRotation;
                var seatGo = new GameObject("Seat");
                seatGo.transform.SetParent(chair.transform, false);
                var bc = seatGo.AddComponent<BoxCollider>();
                bc.center = new Vector3(0, 0.45f, 0); bc.size = new Vector3(0.44f, 0.9f, 0.44f);
                var st = seatGo.AddComponent<VRC.SDK3.Components.VRCStation>();
                var enter = new GameObject("Enter").transform; enter.SetParent(seatGo.transform, false); enter.localPosition = new Vector3(0, 0.0f, 0.02f);
                var exit = new GameObject("Exit").transform; exit.SetParent(seatGo.transform, false); exit.localPosition = new Vector3(0, 0, -0.55f);
                st.PlayerMobility = VRC.SDKBase.VRCStation.Mobility.Immobilize;
                st.seated = true;
                st.disableStationExit = false;
                st.canUseStationFromStation = false;
                st.stationEnterPlayerLocation = enter;
                st.stationExitPlayerLocation = exit;
                var ms = Add<MjSeat>(seatGo);
                ms.seat = s; ms.table = table; ms.station = st;
                seats[s] = ms;

                var an = new GameObject("PanelAnchor_" + s).transform;
                an.SetParent(tableRoot, false);
                an.position = SeatPos(s, new Vector3(0, 0.795f, -0.50f)); // 座ったときの目の高さから河の 3 段目が見えるように下げる（上のスコアバーの分だけさらに 1.5 cm）
                an.rotation = SeatRot(s) * Quaternion.Euler(45f, 0, 0);
                anchors[s] = an;

                var tm = GameObject.CreatePrimitive(PrimitiveType.Cube);
                // リーチ棒（白い細い棒、牌 4.5 枚分）
                tm.name = "RiichiStick_" + s;
                UnityEngine.Object.DestroyImmediate(tm.GetComponent<Collider>());
                tm.transform.SetParent(tableRoot, false);
                // 中央の表示の面（0.7015）の上、その席の側の縁寄りに平らに置く（河に隠れない）。
                // 面から 0.5 mm ＋ 棒の厚みの半分。点の行（〜0.050）より外側（0.058）
                tm.transform.position = SeatPos(s, new Vector3(0, 0.7015f + 0.0005f + 0.002f, -0.058f));
                tm.transform.rotation = SeatRot(s);
                tm.transform.localScale = new Vector3(0.10f, 0.004f, 0.008f);
                tm.GetComponent<Renderer>().sharedMaterial = mats["RiichiStick"];
                var dot = GameObject.CreatePrimitive(PrimitiveType.Cylinder); // 真ん中の赤い点
                dot.name = "Dot";
                UnityEngine.Object.DestroyImmediate(dot.GetComponent<Collider>());
                dot.transform.SetParent(tm.transform, false);
                dot.transform.localPosition = new Vector3(0, 0.55f, 0);
                dot.transform.localScale = new Vector3(0.05f, 0.1f, 0.6f);
                dot.GetComponent<Renderer>().sharedMaterial = mats["RiichiDot"];
                tm.SetActive(false);
                turnMarks[s] = tm;
            }
            table.seats = seats;
            table.cutin = BuildCutin(tableRoot);

            BuildPanel(panel, game, table, input, anchors, tableRoot);
            // 卓のモード（インスタンスのオーナーが決める。ボタンは Lineup のパネルの下）
            modeC = Add<JtMode>("JtMode", tableRoot);
            modeC.table = table;
            table.mode = modeC;
            if (table.net != null) table.net.mode = modeC;
            BuildHud(hud, game, table, textC, yaku, turnMarks, tableRoot);
            BuildGuide(textC, panel, hud, tableRoot);

            foreach (var b in All) UdonSharpEditorUtility.CopyProxyToUdon(b);
            foreach (var ms in seats) UB(ms).interactText = "座る";

            if (!AssetDatabase.IsValidFolder("Assets/JanTable/Scenes")) AssetDatabase.CreateFolder("Assets/JanTable", "Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            BakeLighting(scene);
            Log.Append("シーンを保存: ").Append(ScenePath).Append("（UdonSharpBehaviour ").Append(All.Count).Append(" 個）\n");
        }

        // 光のベイク。設定は Assets/JanTable/Scenes/JanTable_Lighting.lighting に書き、結果はシーンの横の JanTable/ に入る。
        // 動くオブジェクトの光はライトプローブ（部屋の格子と、卓の周りを細かく）。-bake 0 でベイクしない（ライトの設定はそのまま。見た目は暗くなる）
        const string LightingPath = "Assets/JanTable/Scenes/JanTable_Lighting.lighting";
        static float FillIntensity => float.TryParse(JtBuild.GetArg("-fill"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 0.35f;
        private static void BakeLighting(UnityEngine.SceneManagement.Scene scene)
        {
            var probes = new GameObject("LightProbes").AddComponent<LightProbeGroup>();
            var pts = new List<Vector3>();
            for (float x = -3f; x <= 3.01f; x += 1f)
                for (float z = -3f; z <= 3.01f; z += 1f)
                    foreach (float y in new[] { 0.25f, 1.1f, 2.2f }) pts.Add(new Vector3(x, y, z));
            for (int i = 0; i < 16; i++) // 卓の周り（席・人の体の高さ）と卓の上
            {
                float a = i * Mathf.PI / 8f;
                foreach (float r in new[] { 0.6f, 1.05f })
                    foreach (float y in new[] { 0.5f, 0.85f, 1.3f }) pts.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
            }
            foreach (var p in new[] { new Vector3(0, 0.78f, 0), new Vector3(0.25f, 0.78f, 0), new Vector3(-0.25f, 0.78f, 0), new Vector3(0, 0.78f, 0.25f), new Vector3(0, 0.78f, -0.25f) }) pts.Add(p);
            probes.probePositions = pts.ToArray();

            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingPath);
            if (ls == null) { ls = new LightingSettings { name = "JanTable_Lighting" }; AssetDatabase.CreateAsset(ls, LightingPath); }
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.Subtractive;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU; // GPU（OpenCL）は batchmode で Unity ごと落ちることがある
            ls.lightmapResolution = 40f;   // 1 m あたりのテクセル（低いと床に縞が出る）
            ls.lightmapPadding = 4;
            ls.lightmapMaxSize = 1024;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.ao = true; ls.aoMaxDistance = 0.4f;
            ls.directSampleCount = 32; ls.indirectSampleCount = 256; ls.environmentSampleCount = 128; ls.maxBounces = 2;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;
            EditorSceneManager.SaveScene(scene, ScenePath);
            if (JtBuild.GetArg("-bake") == "0") { Log.Append("光のベイク: しない（-bake 0）\n"); return; }
            var t0 = EditorApplication.timeSinceStartup;
            // ベイクの点光源の減衰を、リアルタイムのときと同じ従来の式にする（既定の逆二乗では、離れた壁が暗くなりすぎる）
            UnityEngine.Experimental.GlobalIllumination.Lightmapping.SetDelegate((Light[] requests, Unity.Collections.NativeArray<UnityEngine.Experimental.GlobalIllumination.LightDataGI> lightsOutput) =>
            {
                var ld = new UnityEngine.Experimental.GlobalIllumination.LightDataGI();
                for (int i = 0; i < requests.Length; i++)
                {
                    var l = requests[i];
                    switch (l.type)
                    {
                        case LightType.Directional: { var d = new UnityEngine.Experimental.GlobalIllumination.DirectionalLight(); UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(l, ref d); ld.Init(ref d); break; }
                        case LightType.Point: { var p = new UnityEngine.Experimental.GlobalIllumination.PointLight(); UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(l, ref p); ld.Init(ref p); break; }
                        case LightType.Spot: { var s = new UnityEngine.Experimental.GlobalIllumination.SpotLight(); UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(l, ref s); ld.Init(ref s); break; }
                        default: ld.InitNoBake(l.GetInstanceID()); break;
                    }
                    ld.falloff = UnityEngine.Experimental.GlobalIllumination.FalloffType.Legacy;
                    lightsOutput[i] = ld;
                }
            });
            bool ok = Lightmapping.Bake();
            UnityEngine.Experimental.GlobalIllumination.Lightmapping.ResetDelegate();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Log.Append("光のベイク: ").Append(ok ? "成功" : "[エラー] 失敗").Append("・").Append((EditorApplication.timeSinceStartup - t0).ToString("F0")).Append(" 秒・ライトマップ ")
               .Append(LightmapSettings.lightmaps.Length).Append(" 枚・ライトプローブ ").Append(pts.Count).Append('\n');
        }

        // 上がりのカットイン（MjCutin）: 卓の上の斜めのパネル（上がった人の名前と「ツモ」「ロン」の文字だけ）
        private static MjCutin BuildCutin(Transform tableRoot)
        {
            var board = new GameObject("CutinBoard").transform;
            board.SetParent(tableRoot, false);
            board.localPosition = new Vector3(0, 1.10f, -0.3f);
            var cv = Canvas("CutinCanvas", board, new Vector2(1000, 420), 0.0007f, false);
            cv.GetComponent<Canvas>().sortingOrder = 100; // ほかのパネル（結果のパネル 11 など）より必ず手前に描く
            var band = Rect("Band", cv.transform, Vector2.zero, new Vector2(1000, 420));
            var tilt = Rect("Tilt", band, Vector2.zero, new Vector2(1000, 420));
            tilt.localRotation = Quaternion.Euler(0, 0, 7f);
            Img("Back", tilt, Vector2.zero, new Vector2(1240, 300), UiHeader).raycastTarget = false; // 不透明（奥が透けないように）
            Img("LineTop", tilt, new Vector2(0, 156), new Vector2(1240, 12), UiAccent).raycastTarget = false;
            Img("LineBottom", tilt, new Vector2(0, -156), new Vector2(1240, 12), UiAccent).raycastTarget = false;
            var label = Txt("Label", tilt, new Vector2(0, 30), new Vector2(900, 170), 130, TextAnchor.MiddleCenter, new Color(1f, 0.88f, 0.35f), true);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            var who = Txt("Name", tilt, new Vector2(0, -90), new Vector2(900, 70), 44, TextAnchor.MiddleCenter, Color.white, true);
            who.horizontalOverflow = HorizontalWrapMode.Overflow;
            ApplyOverlay(tilt); // バーは常に手前に

            var c = Add<MjCutin>("MjCutin", tableRoot); // テスト（JtTableTest）が名前で探すので、型の名前と同じにする
            c.root = board; c.band = band; c.label = label; c.nameText = who; c.tableCenter = tableRoot;
            Log.Append("カットイン: 板 CutinBoard\n");
            return c;
        }

        // ガイドブック（各自の手元に出す本。同期しない）。開くボタンは手牌のパネルの右上と、中央のパネルの右下（見学者・座る前）
        private static void BuildGuide(MjText textC, MjPanel panel, MjHud hud, Transform parent)
        {
            var guide = Add<MjGuide>("Guide", parent);
            guide.text = textC;
            var gub = UB(guide);
            var cv = Canvas("GuideCanvas", guide.transform, new Vector2(760, 600), 0.0005f, true);
            cv.GetComponent<Canvas>().sortingOrder = 20;
            var t = cv.transform;
            Img("Back", t, Vector2.zero, new Vector2(760, 600), UiPanelSolid).raycastTarget = false;
            Img("Spine", t, new Vector2(0, 268), new Vector2(760, 64), UiHeader).raycastTarget = false;
            guide.titleText = Txt("Title", t, new Vector2(0, 268), new Vector2(720, 56), 34, TextAnchor.MiddleCenter, Color.white, true);
            var body = Txt("Body", t, new Vector2(0, -5), new Vector2(710, 450), 22, TextAnchor.UpperLeft, UiText, false);
            body.supportRichText = true;
            // 字の大きさはページによらず同じにする（自動の大きさではページごとに違って見える）。
            // いちばん長いページ（役 2 翻から、16 行）が収まる大きさと行間
            body.resizeTextForBestFit = false;
            body.lineSpacing = 0.85f;
            body.verticalOverflow = VerticalWrapMode.Truncate;
            guide.bodyText = body;
            guide.pageText = Txt("Page", t, new Vector2(0, -262), new Vector2(200, 40), 24, TextAnchor.MiddleCenter, UiTextSub, true);
            var bp = Btn("Prev", t, new Vector2(-270, -262), new Vector2(170, 56), UiBtn, gub, "PrevPage");
            Txt("Label", bp.transform, Vector2.zero, new Vector2(160, 50), 26, TextAnchor.MiddleCenter, UiText, true).text = MjText.BtnGuidePrev;
            var bn = Btn("Next", t, new Vector2(270, -262), new Vector2(170, 56), UiBtn, gub, "NextPage");
            Txt("Label", bn.transform, Vector2.zero, new Vector2(160, 50), 26, TextAnchor.MiddleCenter, UiText, true).text = MjText.BtnGuideNext;
            var bc = Btn("Close", t, new Vector2(320, 268), new Vector2(100, 46), UiAccent2, gub, "Close");
            Txt("Label", bc.transform, Vector2.zero, new Vector2(96, 42), 22, TextAnchor.MiddleCenter, Color.white, true).text = MjText.BtnGuideClose;
            guide.root = cv;
            // （絵のページは無い）
            // 手牌のパネルの右上（スコアバーの右）に小さな「ガイド」
            var pcv = panel.transform.Find("PanelCanvas");
            var pg = Btn("GuideButton", pcv, new Vector2(500, 241), new Vector2(86, 50), UiBtn, gub, "Toggle");
            Txt("Label", pg.transform, Vector2.zero, new Vector2(84, 46), 20, TextAnchor.MiddleCenter, Color.white, true).text = MjText.BtnGuide;
            // 中央のパネルの右下（見学者・座る前に押せる。パネルは見る人の方を向く）
            var bcv = hud.board.Find("BoardCanvas");
            var bg = Btn("GuideBookButton", bcv, new Vector2(320, 245), new Vector2(160, 50), UiBtn, gub, "Toggle");
            Txt("Label", bg.transform, Vector2.zero, new Vector2(156, 38), 20, TextAnchor.MiddleCenter, Color.white, true).text = MjText.BtnGuideBook;
            hud.guideBoardBtnGo = bg.gameObject; // 座って打つ間は隠す（パネルに「ガイド」がある）
        }

        private static void BuildPanel(MjPanel panel, MjGame game, MjTable table, MjTableInput input, Transform[] anchors, Transform parent)
        {
            var ub = UB(panel);
            panel.transform.SetPositionAndRotation(anchors[0].position, anchors[0].rotation);
            var cv = Canvas("PanelCanvas", panel.transform, new Vector2(1100, 580), 0.0005f, true);
            var t = cv.transform;
            // 並び（上から）: 手牌 → 操作のボタン → 案内 → 説明。ボタンは手牌の下（手前）に置き、卓の上の牌を隠さない
            // 手牌の列の後ろだけ不透明（裏の卓が透けて 2 重に見えないように）、下の部分は薄く
            Img("Back", t, new Vector2(0, -20), new Vector2(1090, 220), new Color(UiPanel.r, UiPanel.g, UiPanel.b, 0.45f)).raycastTarget = false;
            Img("HandBack", t, new Vector2(0, 150), new Vector2(1090, 120), UiPanelSolid).raycastTarget = false;
            // スコアバー: 4 人の点（自分から見た並び）と ▶・● の意味
            // スコアバーは手牌の列より狭く（左右の席の牌を隠さないように）
            Img("ScoreBand", t, new Vector2(0, 241), new Vector2(960, 62), UiBand).raycastTarget = false; // 幅は左右の席の牌を隠さない 960 のまま
            // 本場・リーチ棒の表示で文字が長くなっても、最後の人の点数が「ガイド」のボタン（x 457〜543）の下に隠れないよう、
            // 文字の範囲をボタンの手前（右の端 405）までにし、長いときは自動で縮める（21 → 14）
            panelScoresText = Txt("Scores", t, new Vector2(-25, 251), new Vector2(860, 34), 21, TextAnchor.MiddleCenter, Color.white, true);
            panelScoresText.resizeTextForBestFit = true; panelScoresText.resizeTextMinSize = 14; panelScoresText.resizeTextMaxSize = 21;
            panelScoresText.verticalOverflow = VerticalWrapMode.Truncate;
            // 横は折り返しにしておく（Overflow にすると自動で縮める処理が幅では働かず、本場とリーチ棒が付くと左右にはみ出す）。
            // 高さ 34 に 2 行は入らないので、1 行に収まる大きさまで縮む
            panelScoresText.horizontalOverflow = HorizontalWrapMode.Wrap;
            legendTextC = Txt("Legend", t, new Vector2(0, 222), new Vector2(1070, 22), 17, TextAnchor.MiddleCenter, new Color(1f, 0.9f, 0.6f), true);
            legendTextC.text = MjText.LabelLegend;
            // テンパイのときの「待ち: 〜」（凡例と同じ行。凡例より優先）
            panel.waitText = Txt("Wait", t, new Vector2(0, 222), new Vector2(1070, 22), 18, TextAnchor.MiddleCenter, new Color(0.7f, 1f, 0.7f), true);
            panel.waitText.horizontalOverflow = HorizontalWrapMode.Overflow;
            panel.waitText.text = "";
            // 時間切れの残り秒（人が 2 人以上の同期のときだけ。10 秒から）。パネルの右下に小さく
            panel.timerText = Txt("Timer", t, new Vector2(440, -42), new Vector2(200, 40), 26, TextAnchor.MiddleRight, new Color(1f, 0.6f, 0.4f), true);
            panel.game = game; panel.table = table; panel.input = input; panel.root = cv; panel.anchors = anchors;
            panel.infoText = Txt("Info", t, new Vector2(0, -42), new Vector2(1060, 44), 30, TextAnchor.MiddleCenter, Color.white, true);
            panel.helpText = Txt("Help", t, new Vector2(0, -88), new Vector2(1060, 50), 22, TextAnchor.UpperCenter, new Color(0.85f, 0.95f, 0.85f));
            // 操作のボタン: 手牌の列のすぐ下に、右から並べる（1 つ目が一番右）
            var aB = new Button[8]; var aL = new Text[8]; var aI = new RawImage[32]; var aS = new Text[8]; var aR = new RectTransform[32]; var aF = new Image[32]; var aBg = new Image[8]; var aD = new Image[32];
            for (int k = 0; k < 8; k++)
            {
                var b = Btn("Act_" + k, t, new Vector2(470 - k * 134, 40), new Vector2(128, 104), UiAccent, ub, "A" + k);
                aB[k] = b;
                aBg[k] = (Image)b.targetGraphic;
                // サブラベルを 2 行まで出す（役なし注意／リーチ不可 と チーの形の名前）ので、欄を上下に広げる
                aL[k] = Txt("Label", b.transform, new Vector2(0, 35), new Vector2(124, 36), 26, TextAnchor.MiddleCenter, Color.black, true);
                aL[k].horizontalOverflow = HorizontalWrapMode.Overflow;
                aS[k] = Txt("Sub", b.transform, new Vector2(0, 9), new Vector2(124, 30), 15, TextAnchor.MiddleCenter, new Color(0.2f, 0.1f, 0f), true);
                aS[k].horizontalOverflow = HorizontalWrapMode.Overflow;
                aS[k].verticalOverflow = VerticalWrapMode.Overflow;
                aS[k].supportRichText = true;
                aS[k].lineSpacing = 0.9f;
                for (int j = 0; j < 4; j++)
                {
                    // 鳴く牌の橙の枠（牌の後ろに少し大きく）
                    var fr = Img("Frame" + j, b.transform, new Vector2(-45 + j * 30, -28), new Vector2(34, 44), new Color(1f, 0.45f, 0.05f, 1f));
                    fr.raycastTarget = false; fr.gameObject.SetActive(false);
                    aF[k * 4 + j] = fr;
                    var ri = Rect("Tile" + j, b.transform, new Vector2(-45 + j * 30, -28), new Vector2(28, 38)).gameObject.AddComponent<RawImage>();
                    ri.texture = atlas; ri.raycastTarget = false;
                    aI[k * 4 + j] = ri;
                    aR[k * 4 + j] = ri.rectTransform;
                }
                // ドラの小さな印（ボタンの牌の画像の右上。牌より後に作って手前に描く）
                for (int j = 0; j < 4; j++)
                {
                    // 白い縁の中に赤い丸。牌の右上の角に半分はみ出させて、牌の柄（5 筒の赤など）と紛れないようにする
                    var dm = Img("Dora" + j, b.transform, new Vector2(-32 + j * 30, -10), new Vector2(13, 13), Color.white);
                    dm.sprite = bubbleSprite; dm.raycastTarget = false;
                    var dd = Img("Dot", dm.transform, Vector2.zero, new Vector2(9, 9), new Color(0.9f, 0.1f, 0.1f, 1f));
                    dd.sprite = bubbleSprite; dd.raycastTarget = false;
                    dm.gameObject.SetActive(false);
                    aD[k * 4 + j] = dm;
                }
            }
            panel.actDora = aD;
            panel.actSub = aS;
            panel.actBg = aBg;
            panel.actImgRt = aR;
            panel.actFrame = aF;
            // 自分の副露の欄（手牌の列の右。位置は MjPanel が並べる）。枠を先に作って牌の後ろにする
            var mI = new RawImage[16]; var mR = new RectTransform[16]; var mF = new Image[16];
            for (int i = 0; i < 16; i++)
            {
                var fr = Img("MeldFrame_" + i, t, new Vector2(0, 134), new Vector2(54, 72), new Color(1f, 0.45f, 0.05f, 1f));
                fr.raycastTarget = false; fr.gameObject.SetActive(false);
                mF[i] = fr;
            }
            panel.meldFrame = mF;
            for (int i = 0; i < 16; i++)
            {
                var ri = Rect("Meld_" + i, t, new Vector2(0, 134), new Vector2(46, 64)).gameObject.AddComponent<RawImage>();
                ri.texture = atlas; ri.raycastTarget = false;
                ri.gameObject.SetActive(false);
                mI[i] = ri; mR[i] = ri.rectTransform;
            }
            panel.meldImg = mI; panel.meldRt = mR;
            var hB = new Button[14]; var hI = new RawImage[14]; var hF = new Image[14]; var hD = new Image[14];
            for (int i = 0; i < 14; i++)
            {
                float x = -480 + i * 72 + (i == 13 ? 12 : 0);
                var b = Btn("Hand_" + i, t, new Vector2(x, 150), new Vector2(68, 96), Color.white, ub, "H" + i);
                var cb = b.colors; cb.disabledColor = Color.white; cb.normalColor = Color.white; b.colors = cb;
                hB[i] = b; hF[i] = (Image)b.targetGraphic;
                var ri = Rect("Face", b.transform, Vector2.zero, new Vector2(64, 90)).gameObject.AddComponent<RawImage>(); // 縁は 2px（隙間に色の切れ端が見えないように細く）
                ri.texture = atlas; ri.raycastTarget = false;
                hI[i] = ri;
                // ドラ（赤 5 を含む）の小さな印: 牌の右上の赤い丸（文は足さない）
                // 白い縁の中に赤い丸。牌の右上の角に半分はみ出させて、牌の柄と紛れないようにする
                var dm = Img("Dora", b.transform, new Vector2(31, 45), new Vector2(20, 20), Color.white);
                dm.sprite = bubbleSprite; dm.raycastTarget = false;
                var dd = Img("Dot", dm.transform, Vector2.zero, new Vector2(14, 14), new Color(0.9f, 0.1f, 0.1f, 1f));
                dd.sprite = bubbleSprite; dd.raycastTarget = false;
                dm.gameObject.SetActive(false);
                hD[i] = dm;
            }
            panel.handDora = hD;
            panel.actBtn = aB; panel.actLabel = aL; panel.actImg = aI;
            panel.handBtn = hB; panel.handImg = hI; panel.handFrame = hF;
        }

        private static void BuildHud(MjHud hud, MjGame game, MjTable table, MjText textC, MjYaku yaku, GameObject[] turnMarks, Transform parent)
        {
            var tableUb = UB(table);
            hud.game = game; hud.table = table; hud.text = textC; hud.yaku = yaku; hud.riichiStick = turnMarks;
            // 中央のパネル
            var board = new GameObject("Board").transform;
            board.SetParent(parent, false);
            board.position = new Vector3(0, 1.42f, 0);
            var cv = Canvas("BoardCanvas", board, new Vector2(820, 800), 0.0007f, true); // 終局の「始める」（-345）まで押せる高さ
            var t = cv.transform;
            hud.board = board;
            var head = Img("Head", t, new Vector2(0, 245), new Vector2(820, 70), UiHeader);
            head.raycastTarget = false;
            hud.headGo = head.gameObject;
            hud.roundText = Txt("Round", t, new Vector2(0, 245), new Vector2(800, 64), 32, TextAnchor.MiddleCenter, Color.white, true);
            cv.GetComponent<Canvas>().sortingOrder = 10; // 席のネームプレート・吹き出しより手前に描く
            var stBack = Img("StatusBack", t, new Vector2(0, 158), new Vector2(820, 96), UiBand); // 見出しと重ならない（110〜206）
            stBack.raycastTarget = false;
            hud.statusBackGo = stBack.gameObject;
            hud.panelScores = panelScoresText;
            hud.statusText = Txt("Status", t, new Vector2(0, 160), new Vector2(800, 106), 32, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.7f), true);
            // 結果のパネルは中央のパネルとは別のオブジェクトにする。座った人には卓の上の手前（向かいの人の頭より低い所）に傾けて置き、
            // 見学者には中央のパネルの位置に出す（MjHud が毎回置く）。中央のパネルの上では向かいの人の頭に重なるため
            var resTf = new GameObject("ResultBoard").transform;
            resTf.SetParent(parent, false);
            resTf.position = new Vector3(0, 1.36f, 0);
            var resCv = Canvas("ResultCanvas", resTf, new Vector2(780, 460), 0.0005f, false);
            resCv.GetComponent<Canvas>().sortingOrder = 11;
            var res = Img("Result", resCv.transform, Vector2.zero, new Vector2(780, 460), UiPanelSolid);
            { var ro = res.gameObject.AddComponent<Outline>(); ro.effectColor = new Color(1f, 0.76f, 0.28f, 0.55f); ro.effectDistance = new Vector2(3f, -3f); } // カットインと重なっても境目が見えるように
            res.raycastTarget = false;
            hud.resultGo = res.gameObject;
            hud.resultTf = resTf;
            // 開始前のパネルの後ろ全体（見出し〜Lineup。隙間から奥の席のネームプレートがのぞかないように。始めるボタンより先に作って後ろに描く）
            var idleBack = Img("IdleBack", t, new Vector2(0, -2), new Vector2(820, 416), UiPanelSolid); // 不透明（奥のネームプレートが透けないように）
            idleBack.raycastTarget = false;
            idleBack.transform.SetSiblingIndex(0); // 見出し・案内の文より後ろに描く
            hud.idleBackGo = idleBack.gameObject;
            hud.resultText = Txt("ResultText", res.transform, new Vector2(0, 0), new Vector2(740, 440), 34, TextAnchor.MiddleCenter, UiText, true); // 太字で読みやすく
            // 長い結果はパネルに収まるように縮める（短ければ大きく、中央に）
            hud.resultText.resizeTextForBestFit = true;
            hud.resultText.resizeTextMinSize = 16;
            hud.resultText.resizeTextMaxSize = 34;
            hud.resultText.verticalOverflow = VerticalWrapMode.Truncate;
            hud.resultTextRt = hud.resultText.rectTransform;
            // 上がった人の手牌と上がり牌（結果のパネルの下部。位置は MjHud が並べる）。上がり牌の橙の枠を先に作って後ろにする
            var wf = Img("WinTileFrame", res.transform, new Vector2(0, -193), new Vector2(38, 50), new Color(1f, 0.45f, 0.05f, 1f));
            wf.raycastTarget = false; wf.gameObject.SetActive(false);
            hud.winTileFrame = wf;
            var wti = new RawImage[24];
            for (int i = 0; i < 24; i++)
            {
                var ri = Rect("WinTile_" + i, res.transform, new Vector2(0, -193), new Vector2(32, 44)).gameObject.AddComponent<RawImage>();
                ri.texture = atlas; ri.raycastTarget = false;
                ri.gameObject.SetActive(false);
                wti[i] = ri;
            }
            hud.winTileImg = wti;
            // 下の端が Lineup のパネル（上の端 -10）に覆われないよう、高さ 80・中心 36（-4〜76）
            var sb = Btn("StartButton", t, new Vector2(0, 36), new Vector2(300, 80), UiAccent, tableUb, "StartGame");
            Txt("Label", sb.transform, Vector2.zero, new Vector2(290, 74), 40, TextAnchor.MiddleCenter, Color.black, true).text = MjText.BtnStart;
            hud.startBtnGo = sb.gameObject;
            hud.startBtn = sb;
            hud.startRt = (RectTransform)sb.transform;
            hud.legendText = legendTextC;
            // 開始前のパネル: 座っている人の数と、始めるのにあと何人要るか（MjHud が書く）
            var lu = Rect("Lineup", t, new Vector2(0, -110), new Vector2(800, 200)).gameObject;
            Img("LineupBack", lu.transform, Vector2.zero, new Vector2(820, 200), UiPanelSolid).raycastTarget = false; // 奥の席のネームプレートが透けて重ならないように
            hud.lineupText = Txt("Names", lu.transform, new Vector2(0, 20), new Vector2(790, 130), 30, TextAnchor.MiddleCenter, Color.white, true);
            hud.lineupText.horizontalOverflow = HorizontalWrapMode.Overflow;
            // 卓のモードの欄（Lineup のパネルの下に付ける。終局でパネルが動いても一緒に動く）
            // 文字は最大 26、名前が長ければ 16 まで縮める（立った視点・終局の後でも読める大きさ）。欄の高さを詰めて、終局の後の結果のパネルとの間を空ける
            // 幅 780（パネルから左右にはみ出さない）・パネルとの間 8・角を丸める（UiRoundNames に ModeBack）・内側の余白
            var md = Rect("ModeRow", lu.transform, new Vector2(0, -154), new Vector2(780, 88)).gameObject; // 高さ 88（上下が詰まらず、文字が小さくならない）
            Img("ModeBack", md.transform, Vector2.zero, new Vector2(780, 88), UiPanelSolid).raycastTarget = false;
            // モードと局の数のボタン 2 つを右に縦に並べ、文は左に広く（文 -380〜180・ボタン 196〜376）
            hud.modeText = Txt("ModeText", md.transform, new Vector2(-100, 0), new Vector2(560, 80), 28, TextAnchor.MiddleLeft, UiText, true);
            hud.modeText.horizontalOverflow = HorizontalWrapMode.Wrap;
            hud.modeText.verticalOverflow = VerticalWrapMode.Truncate; // はみ出しを許すと、Best Fit の設定が効かず、折れた行が欄の外へ出る
            hud.modeText.resizeTextForBestFit = true; hud.modeText.resizeTextMinSize = 16; hud.modeText.resizeTextMaxSize = 26;
            // ボタンは高さ 32・上下に約 10 px（下のボタンがモードの行の背景（ModeBack）の縁に付いて見えないように）
            var mb = Btn("ModeButton", md.transform, new Vector2(286, 18), new Vector2(180, 32), UiBtn, UB(modeC), "Toggle");
            hud.modeBtn = mb;
            hud.modeBtnLabel = Txt("Label", mb.transform, Vector2.zero, new Vector2(170, 30), 24, TextAnchor.MiddleCenter, UiText, true);
            hud.modeBtnLabel.verticalOverflow = VerticalWrapMode.Truncate;
            hud.modeBtnLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            hud.modeBtnLabel.resizeTextForBestFit = true; hud.modeBtnLabel.resizeTextMinSize = 16; hud.modeBtnLabel.resizeTextMaxSize = 24;
            var lb = Btn("ModeButton", md.transform, new Vector2(286, -18), new Vector2(180, 32), UiBtn, UB(modeC), "ToggleLength");
            lb.gameObject.name = "LengthButton";
            hud.lenBtn = lb;
            hud.lenBtnLabel = Txt("Label", lb.transform, Vector2.zero, new Vector2(170, 30), 24, TextAnchor.MiddleCenter, UiText, true);
            hud.lenBtnLabel.verticalOverflow = VerticalWrapMode.Truncate;
            hud.lenBtnLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            hud.lenBtnLabel.resizeTextForBestFit = true; hud.lenBtnLabel.resizeTextMinSize = 16; hud.lenBtnLabel.resizeTextMaxSize = 24;
            hud.mode = modeC;
            hud.lineupGo = lu;
            hud.lineupRt = (RectTransform)lu.transform;
            // 局の始まりの表示（「東 2 局」を短く大きく。中央のパネルより下、卓の上の方に）
            var bn = new GameObject("Banner").transform;
            bn.SetParent(board, false);
            bn.localPosition = new Vector3(0, -0.12f, 0); // 約 1.30 m。席 0 の人の頭（上 1.33 m）の後ろに立って見ても隠れない
            // 座った視点で左右の席の手前のオブジェクトと重ならないよう、幅 400 px（0.28 m。中心から ±0.14 m）・文字 84
            var bnc = Canvas("BannerCanvas", bn, new Vector2(400, 130), 0.0007f, false);
            bnc.GetComponent<Canvas>().sortingOrder = 12;
            Img("Back", bnc.transform, Vector2.zero, new Vector2(400, 130), UiPanelSolid).raycastTarget = false;
            hud.bannerText = Txt("Text", bnc.transform, Vector2.zero, new Vector2(390, 120), 84, TextAnchor.MiddleCenter, new Color(1f, 0.92f, 0.65f), true);
            hud.bannerText.horizontalOverflow = HorizontalWrapMode.Overflow;
            hud.bannerGo = bn.gameObject;

            // 卓の中央の窪み（0.20 四方）に、局・点数・手番を出す（座った視点で見える）
            var ctr = new GameObject("CenterDisplay").transform;
            ctr.SetParent(parent, false);
            ctr.position = new Vector3(0, 0.7015f, 0); // ラシャより 1.5 mm 上（窪みの底では河の牌の陰に入るため）
            ctr.localRotation = Quaternion.Euler(90f, 0, 0);
            var cc = Canvas("CenterCanvas", ctr, new Vector2(260, 260), 0.0005f, false); // 0.13 m 四方（端は 0.065）
            var ct = cc.transform;
            hud.centerTf = ctr;
            Img("Back", ct, Vector2.zero, new Vector2(260, 260), UiPanelSolid).raycastTarget = false;
            // 局は大きく真ん中、本場・供託・残りはその下。4 人の点は各辺の近く（リーチ棒は辺の上 0.055 = 110px に載る）
            hud.centerRound = Txt("Round", ct, new Vector2(0, 24), new Vector2(200, 52), 44, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.75f), true);
            hud.centerInfo = Txt("Info", ct, new Vector2(0, -30), new Vector2(220, 52), 40, TextAnchor.MiddleCenter, Color.white, true); // 残りの枚数（大きく）
            hud.centerInfo.horizontalOverflow = HorizontalWrapMode.Overflow;
            var cs = new Text[4];
            // 中央へ寄せる（窪みの縁から 2 cm 内側。手前の行が河の 1 段目に隠れないように）
            cs[0] = Txt("Score0", ct, new Vector2(0, -78), new Vector2(200, 30), 24, TextAnchor.MiddleCenter, Color.white, true);   // 手前（自分）
            cs[1] = Txt("Score1", ct, new Vector2(84, 0), new Vector2(200, 30), 22, TextAnchor.MiddleCenter, Color.white, true);    // 右
            cs[2] = Txt("Score2", ct, new Vector2(0, 84), new Vector2(200, 30), 22, TextAnchor.MiddleCenter, Color.white, true);    // 奥
            cs[3] = Txt("Score3", ct, new Vector2(-84, 0), new Vector2(200, 30), 22, TextAnchor.MiddleCenter, Color.white, true);   // 左
            // 左右の点は縦に置く（その席の方へ向けて読める向き）
            cs[1].rectTransform.localRotation = Quaternion.Euler(0, 0, 90f);
            cs[3].rectTransform.localRotation = Quaternion.Euler(0, 0, -90f);
            cs[2].rectTransform.localRotation = Quaternion.Euler(0, 0, 180f);
            foreach (var x in cs) x.horizontalOverflow = HorizontalWrapMode.Overflow;
            hud.centerScore = cs;
            var nb = Btn("NextButton", t, new Vector2(0, -292), new Vector2(260, 70), UiAccent, tableUb, "NextRound");
            Txt("Label", nb.transform, Vector2.zero, new Vector2(250, 64), 32, TextAnchor.MiddleCenter, Color.black, true).text = MjText.BtnNext;
            hud.nextBtnGo = nb.gameObject;

            // 席のネームプレート（名前と点数）
            var sc = new Text[4]; var btf = new Transform[4];
            var plates = new Image[4];
            for (int s = 0; s < 4; s++)
            {
                var sign = new GameObject("SeatSign_" + s).transform;
                sign.SetParent(parent, false);
                // 椅子の後ろの上。立ったときの目の高さから見て、奥の席のネームプレートがヘッダー（約 1.50〜1.64 m）の上に出る高さ（座った視点からはヘッダーの下に見える）
                sign.position = SeatPos(s, new Vector3(0, 1.78f, -0.98f));
                var c = Canvas("SignCanvas", sign, new Vector2(580, 260), 0.0011f, false);
                var plate = Img("Plate", c.transform, new Vector2(0, -70), new Vector2(400, 110), UiBand);
                sc[s] = Txt("Score", plate.transform, Vector2.zero, new Vector2(390, 104), 30, TextAnchor.MiddleCenter, Color.white, true);
                btf[s] = sign;
                plates[s] = plate;
            }
            hud.scoreText = sc; hud.bubbleTf = btf;
            hud.plateImg = plates;
        }
    }
}
