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
    /// 上がりのカットイン。バーと「ツモ！／ロン！」・上がった人の名前を、卓の上の斜めのカットインのパネル（root）に出す。
    /// バーが横から滑り込んで止まり、抜けていく。パネルは見る人の方を向く。表示だけで同期しない。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjCutin : UdonSharpBehaviour
    {
        public Transform root;           // カットインのパネル（見る人の方へ向ける）
        public RectTransform band;       // 滑り込むバー
        public Text label;               // 「ツモ！」「ロン！」
        public Text nameText;            // 上がった人の名前
        public Transform tableCenter;    // 卓の中央
        public float inSec = 0.22f, holdSec = 1.3f, outSec = 0.22f; // 滑り込み・止まる・抜ける
        public float bandTravel = 900f;  // バーが動く横の距離（キャンバスの単位）
        // 卓の中央から見る人の方へ・床からの高さ（m）
        public float towardViewer = 0.30f, height = 1.30f;

        [System.NonSerialized] public int showCount;     // テストで読む
        [System.NonSerialized] public int plainCount;    // テストで読む（ShowPlain で出した数）
        [System.NonSerialized] float t0 = -1f;
        [System.NonSerialized] Vector2 labelPos0, namePos0;
        [System.NonSerialized] bool posSaved;

        void Start()
        {
            if (root != null) root.gameObject.SetActive(false);
            SavePos();
        }

        void SavePos()
        {
            if (posSaved) return;
            posSaved = true;
            if (label != null) labelPos0 = label.rectTransform.anchoredPosition;
            if (nameText != null) namePos0 = nameText.rectTransform.anchoredPosition;
        }

        /// <summary>今出ているか（MjHud が、出ている間は結果・順位のパネルを出さないのに使う）。</summary>
        public bool IsShowing() { return t0 >= 0f; }

        /// <summary>上がったとき: バーと「ツモ！／ロン！」・名前を中央に出す。</summary>
        public void ShowPlain(bool tsumo, string who)
        {
            if (root == null) return;
            SavePos();
            t0 = Time.time;
            if (label != null) { label.text = tsumo ? MjText.CutinTsumo : MjText.CutinRon; label.rectTransform.anchoredPosition = new Vector2(0f, labelPos0.y); }
            if (nameText != null) { nameText.text = who; nameText.rectTransform.anchoredPosition = new Vector2(0f, namePos0.y); }
            root.gameObject.SetActive(true);
            showCount++;
            plainCount++;
        }

        void LateUpdate()
        {
            if (t0 < 0f) return;
            float e = Time.time - t0;
            float total = inSec + holdSec + outSec;
            if (e >= total)
            {
                t0 = -1f;
                if (root != null) root.gameObject.SetActive(false);
                return;
            }
            // パネルの位置と向き: 卓の中央から見る人の方へ寄せ、見る人へ向ける
            Vector3 c = tableCenter != null ? tableCenter.position : Vector3.zero;
            VRCPlayerApi lp = Networking.LocalPlayer;
            Vector3 head = (lp != null && lp.IsValid()) ? lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position : c + new Vector3(0, 1.4f, -1.5f);
            Vector3 d = head - c; d.y = 0f;
            if (d.sqrMagnitude < 0.0001f) d = Vector3.back;
            d.Normalize();
            root.position = new Vector3(c.x, height, c.z) + d * towardViewer;
            root.rotation = Quaternion.LookRotation(-d, Vector3.up);
            // バー: 左から滑り込み → 止まる → 右へ抜ける（なめらかに）
            float x;
            if (e < inSec) x = Mathf.Lerp(-bandTravel, 0f, Mathf.SmoothStep(0f, 1f, e / inSec));
            else if (e < inSec + holdSec) x = Mathf.Lerp(0f, 18f, (e - inSec) / holdSec); // 止まっている間もほんの少し流す
            else x = Mathf.Lerp(18f, bandTravel, Mathf.SmoothStep(0f, 1f, (e - inSec - holdSec) / outSec));
            if (band != null) band.anchoredPosition = new Vector2(x, 0f);
        }
    }
}
