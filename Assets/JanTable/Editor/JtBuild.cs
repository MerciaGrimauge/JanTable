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
using System.IO;
using System.Reflection;
using System.Text;
using UdonSharp;
using UdonSharp.Compiler;
using UnityEditor;
using UnityEngine;

namespace JanTable.EditorTools
{
    /// <summary>
    /// batchmode 用のビルドの補助。
    ///   Compile: Assets/JanTable/Scripts 以下の UdonSharpBehaviour にプログラムアセットを作り、UdonSharp でコンパイルする。
    ///            結果を -buildOut のファイルへ書く。終了コード 0 成功 / 2 UdonSharp のエラー / 1 例外。
    /// </summary>
    public static class JtBuild
    {
        private const string ScriptRoot = "Assets/JanTable/Scripts";

        /// <summary>batchmode 用。結果を -buildOut のファイルへ書き、エディタを終える。</summary>
        public static void Compile()
        {
            var sb = new StringBuilder();
            int code = CompileCore(sb);
            string outPath = GetArg("-buildOut");
            if (!string.IsNullOrEmpty(outPath)) File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            EditorApplication.Exit(code);
        }

        /// <summary>エディタのメニュー用。結果をダイアログに出す（エディタは終えない）。</summary>
        [MenuItem("JanTable/1. UdonSharp をコンパイル", false, 1)]
        public static void CompileFromMenu()
        {
            var sb = new StringBuilder();
            int code = CompileCore(sb);
            Debug.Log("[JanTable] " + sb);
            EditorUtility.DisplayDialog("JanTable", (code == 0 ? "コンパイルが終わりました。\n\n" : "コンパイルでエラーが出ました。Console を見てください。\n\n") + sb, "OK");
        }

        /// <summary>プログラムアセットを作ってコンパイルする。戻り値は 0 成功 / 2 UdonSharp のエラー / 1 例外。</summary>
        public static int CompileCore(StringBuilder sb)
        {
            int code = 0;
            Application.LogCallback onLog = (c, s, t) =>
            {
                if (t == LogType.Error || t == LogType.Exception) sb.Append("[エラー] ").Append(c).Append('\n');
            };
            Application.logMessageReceived += onLog;
            try
            {
                int created = 0, total = 0;
                foreach (var guid in AssetDatabase.FindAssets("t:MonoScript", new[] { ScriptRoot }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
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
                sb.Append("UdonSharpBehaviour: ").Append(total).Append(" 件（プログラムアセットを新しく作った物 ").Append(created).Append(" 件）\n");
                typeof(UdonSharpProgramAsset).GetMethod("ClearProgramAssetCache", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
                UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions());
                if (UdonSharpProgramAsset.AnyUdonSharpScriptHasError()) { sb.Append("結果: UdonSharp のコンパイルエラーあり\n"); code = 2; }
                else sb.Append("結果: UdonSharp のコンパイル成功\n");
            }
            catch (Exception e) { sb.Append("[例外] ").Append(e).Append('\n'); code = 1; }
            finally { Application.logMessageReceived -= onLog; }
            return code;
        }

        public static string GetArg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
    }
}
