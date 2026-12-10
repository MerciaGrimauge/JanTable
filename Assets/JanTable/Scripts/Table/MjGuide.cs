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
    /// ガイドブック（役の一覧などは壁でなく、各自が持つガイドブック）。
    /// ローカルのプレイヤーのクライアントだけに出す（同期しない。ほかの人には見えない）。
    /// 開くと、その人の目線の少し下・前に浮かべて、見る人の方を向ける。ページをめくれる。文言は MjText。
    /// 開閉は手牌のパネルの「ガイド」ボタンと、中央のパネルの「ガイドブック」ボタン（席・見学の場所のどちらからも見える）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjGuide : UdonSharpBehaviour
    {
        public MjText text;
        public GameObject root;      // 本の全体（閉じているときは非表示）
        public Text titleText;
        public Text bodyText;
        public Text pageText;
        public float distance = 0.42f;   // 頭からの前の距離
        public float below = 0.16f;      // 目線からの下
        public float tilt = 25f;         // 上を奥へ傾ける角度

        [System.NonSerialized] public int page;
        [System.NonSerialized] public bool isOpen;
        [System.NonSerialized] bool inited;

        void Init()
        {
            if (inited) return;
            inited = true;
            text.BuildGuide();
            if (root != null) root.SetActive(false);
        }

        void Start() { Init(); }

        public void Toggle()
        {
            Init();
            if (isOpen) Close();
            else Open();
        }

        public void Open()
        {
            Init();
            isOpen = true;
            Place();
            root.SetActive(true);
            Show();
        }

        public void Close()
        {
            Init();
            isOpen = false;
            root.SetActive(false);
        }

        public void NextPage()
        {
            Init();
            page = (page + 1) % text.guideTitle.Length;
            Show();
        }

        public void PrevPage()
        {
            Init();
            page = (page + text.guideTitle.Length - 1) % text.guideTitle.Length;
            Show();
        }

        void Show()
        {
            titleText.text = text.guideTitle[page];
            bodyText.text = text.guideBody[page];
            pageText.text = (page + 1) + " / " + text.guideTitle.Length;
        }

        // ローカルのプレイヤーの頭の前・少し下に置き、見る人の方を向ける（向きは水平の向きだけ使う）
        void Place()
        {
            VRCPlayerApi lp = Networking.LocalPlayer;
            if (lp == null) return;
            VRCPlayerApi.TrackingData h = lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            Vector3 fwd = h.rotation * Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
            transform.position = h.position + fwd * distance + Vector3.down * below;
            transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(tilt, 0f, 0f);
        }
    }
}
