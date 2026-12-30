# Requirements — Virtual-Chat-Partner

- **目標專案（Target）**：Virtual-Chat-Partner（VCP），`W:\UnityProject\Virtual-Chat-Partner`。
- **提出專案（Requester）**：UnityExtension，`C:\Users\Yu5h1\Dev\Yu5h1Lib\Unity\UnityExtension`。
- **目前依賴方式**：VCP 的 `Packages/manifest.json` 以 `file:` 絕對路徑引用 UnityExtension 的套件與 Unity Core，共用程式一改 VCP 直接生效。
- **未結案需求數**：0。
- **提出日期**：2026-12-27。
- **驗收責任**：VCP 改接並依自己的驗收條件確認；UnityExtension 確認後更新本檔狀態，再退役 Timer 的內建重複。

背景與改接方式見 [Timer 重構計畫 § 專案改接方式](Timer_Refactor.md#專案改接方式)。

## UNITYEXTENSION-VCP-1 — vcp_AudioClient 的閒置動作改用單次 Timer 加 Repeater

| 欄位 | 內容 |
|---|---|
| **Status** | Done（2026-12-31，VCP `9afec02`）。批次模式核對：每滿 15 秒呼叫、停用時不呼叫、重新啟用後從頭計時；`RepeatCount` 為 0、`_Repeated` 沒有接線。寫入方式見[改接時的場景存檔](Timer_Refactor.md#改接時的場景存檔)。實際播放語音時的開關未核對。 |
| **Requirement** | `Assets/Scene/vcp_AudioClient.unity` 的 `characterplatform` 不再靠 Timer 的內建重複，改成單次 Timer 完成後由場景內嵌的 `RepeaterObject` 再啟動。 |
| **Evidence** | 2026-12-27 文字搜尋：該物件的 `Behaviours.Timer` 為 `Duration: 15`、`RepeatCount: -1`，`_Repeated` 有一筆呼叫 `CharacterOption.TryPlay`，`_FinalRepetition` 與 `_Completed` 為空。同場景 `AudioClient` 的語音開始／結束事件以停用／啟用這個元件來開關。場景在建置清單中但停用。這是 VCP 唯一仍帶非 0 `RepeatCount` 的正式資產。未以 Unity 載入核對。 |
| **Acceptance** | 每滿 15 秒呼叫一次 `TryPlay`，沿用原有參數。語音開始時停用後不再呼叫，語音結束重新啟用後從頭計時 15 秒。該 Timer 的 `RepeatCount` 為 0，`_Repeated` 沒有接線。 |
| **Impact** | 只影響這個場景。不改接的話，內建重複退役後閒置動作只會播一次。 |
| **Workaround** | 無。退役前內建重複照常運作。 |

## UNITYEXTENSION-VCP-2 — 移除對 Timer 重複次數的寫入

| 欄位 | 內容 |
|---|---|
| **Status** | Done（2026-12-31，VCP `cc22459`）。內建重複退役後編譯通過，思考提示重跑：每秒一次、請求結束後不多跳、下一次請求從頭計。 |
| **Requirement** | 刪除 `Assets/Scripts/Request/SequentialChatRequestData.cs` 第 43 行的 `ThinkingTimer.repeatCount = 0;`。 |
| **Evidence** | 思考提示已在 VCP `cfa8249` 改由 `RepeaterObject` 計次，這一行只把舊資料的次數歸零。`ChatScene.unity` 內 `ThinkingTimer` 的 `RepeatCount` 已是 0（2026-12-27 文字搜尋）。這是 VCP 程式中唯一仍碰重複成員的地方。 |
| **Acceptance** | VCP 的程式不再讀寫 Timer 的重複成員，編譯通過，[思考與提醒計時驗證](file:///W:/UnityProject/Virtual-Chat-Partner/Documentation/ThinkingTimer-Validation.md) 的思考提示行為不變。 |
| **Impact** | 不刪除的話，Timer 移除 `repeatCount` 後 VCP 無法編譯。 |
| **Workaround** | 無。退役前這一行可以保留。 |

## 場景下次存檔時的影響

`vcp_AudioClient.unity` 下次用目前版本的編輯器存檔時，會另外重新序列化約 282 個物件，並丟掉目前腳本已沒有的欄位資料。這不是上面的改接造成的：改接只併入兩個區塊。

2026-12-31 試存檔時消失的欄位名（括號是物件數）：`_component`（23）、`_selected`（9）、`_deselected`（9）、`binding`（3）、`skipIndices`（3）、`keyCode`、`State`、`extras`、`Event`、`defaultSetting`、`_DataUpdated`、`LoadFromPlayerPrefsOnAwake`、`SaveOnChanged`（各 2）、`m_ShadowRadius`（1）。其中有些可能是欄位改名後以新名稱寫出（同次新增了 `_rectTransform`、`_ui` 等），沒有逐一核對。存檔前若要保留 `PlayerPreferences` 等設定，先在 Inspector 記下目前的值。
