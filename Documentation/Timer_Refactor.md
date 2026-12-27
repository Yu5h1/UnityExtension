# Timer 重構計畫（單次計時，重複交給 Repeater）

> Task ID: timer-refactor

> 狀態：方向已定案，消費端改接進行到一半，內建重複尚未退役。
>
> 本文件擁有 Timer 的重構方向、受影響專案的盤點與各專案的改接方式。Repeater 與 Resolver 家族的設計在 [原子組件](../.agents/plans/AtomicComponents.md)，Tween 取用時間來源的方式在 [TweenBehaviour 遷移計畫](TweenBehaviour-Migration-Plan.md)，進度在 [Timer 任務卡](../report.json)。

## 系統階層與關係

```text
Yu5h1Lib
├─ DotNet Core：Resolvers
│  └─ Repeater：重複 N 次或一直重複，只管次數
├─ Unity Core：Timer
│  ├─ Timer：一輪計時（延遲、長度、時間來源、完成）
│  ├─ TimerEvent：Timer 加上 Inspector 可接的事件
│  └─ Timer.ISource：scaled／unscaled 時間來源
└─ UnityExtension common
   ├─ Behaviours.Timer：掛在物件上的 Timer 元件
   └─ RepeaterObject：Repeater 的資產包裝與事件

消費端：Timer 完成 → Repeater 計次 → 還有次數就再啟動 Timer
```

Timer 與 Repeater 互不引用。把兩者接起來的是消費端：場景用 UnityEvent 接線，程式在完成回呼裡呼叫。

## 摘要

Timer 目前同時負責「計一輪時間」與「重複幾次」。重構後 Timer 只計一輪，次數交給 Repeater。需要重複的地方由消費端把兩者接起來，Timer 內建的重複功能在所有消費端改接後移除。

## 問題與目標

**問題**

- Timer 把計時與重複次數綁在一起。只想計一輪的消費端也帶著重複的欄位、事件與狀態；想重複別的東西（觸發次數、抽選次數）的消費端又用不到這份計數。
- 重複次數已有獨立的 `Repeater`，觸發事件（`PhysicsEventBase`）已經用它計次。Timer 留著自己的一份，同一件事有兩套寫法。

**目標**

1. Timer、`TimerEvent` 與 `Behaviours.Timer` 只提供單次計時，不再有重複相關的欄位、事件與成員。
2. 需要重複的消費端都改成「單次 Timer 加 Repeater」，行為與改接前一致。
3. 只用單次計時的消費端不需要改程式，場景與 Prefab 資料不遺失。

**完成時看得到的結果**

- 各專案的程式與序列化資料裡找不到內建重複的使用（`RepeatCount` 非 0、`_Repeated`／`_FinalRepetition` 有接線、程式讀寫重複成員）。
- Core 與 common 移除重複成員後，KFC、VCP、蹦火都能編譯，[驗收表](#驗收)的場景行為與改接前相同。

## 現況

| 項目 | 狀態 |
|---|---|
| `Repeater`、`RepeaterObject` | 已存在。[Repeater](../../../DotNet/Source/Resolvers/Repeater.cs) · [RepeaterObject](../Packages/common/Runtime/Resolver/RepeaterObject.cs) |
| 等待物件綁定單一輪 | 已實作（Core `799c47c`）。每次 `Start()` 是新的一輪，舊的 `Wait` 碰不到新一輪。 |
| KFC A005 陷阱 | 已改接（KFC `b8637af`，2026-11-17）。[驗證紀錄](file:///W:/UnityProject/KFC/Documentation/TentacleTrap-Validation.md) |
| VCP 思考提示 | 已改接（VCP `cfa8249`，2026-11-17）。[驗證紀錄](file:///W:/UnityProject/Virtual-Chat-Partner/Documentation/ThinkingTimer-Validation.md) |
| VCP `vcp_AudioClient` 的閒置動作 | 仍用內建重複。 |
| Timer 內建重複 | 仍在 Core。[Timer](../../Core/Runtime/Source/Timer.cs) · [TimerEvent](../../Core/Runtime/Source/TimerEvent.cs) · [Behaviours.Timer](../Packages/common/Runtime/Animation/Timer.cs) |
| 自動測試 | Timer 與 Repeater 都沒有測試。既有證據是上面兩份驗證紀錄與 [KFC 計時與 Tween 接線](Tween-Unity-Validation.md#kfc-計時與-tween-接線)。 |

## 設計

### 責任分工

| 誰 | 負責 |
|---|---|
| Timer | 一輪的延遲、長度、時間來源、進度與完成通知。每次 `Start()` 開始新的一輪。 |
| Repeater | 還能再來幾次。`count` 是可以再啟動的次數，小於 0 表示一直重複。 |
| 消費端 | 決定 Timer 完成後要不要問 Repeater、問到還有次數時要不要再啟動，以及何時重置次數。 |

### 場景接線（Inspector）

1. Timer 的完成事件（`_Completed`）呼叫 `RepeaterObject.Resolve()`。
2. `RepeaterObject` 的 `_resolving`（每成功計一次就觸發）呼叫 Timer 的啟動方法，開始下一輪。
3. `RepeaterObject` 的 `_resolved` 在最後一次成功計次時觸發，表示可再啟動的次數已用完。最後一輪跑完時，Timer 的完成事件照常觸發，這時 `Resolve()` 不再計次，也就不再啟動。

`RepeaterObject` 以場景內嵌的物件建立，每個重複序列各有一份，計數互不影響。KFC A005 是已驗證的範例：[TentacleTrap](file:///W:/UnityProject/KFC/Assets/Script/FX/TentacleTrap.cs) 持有一個 `TimerEvent` 與一個 `RepeaterObject`，啟用時重置次數並啟動，停用時停止。

### 程式接線（C#）

在 Timer 的 `Completed` 回呼裡呼叫 `Repeater.TryResolve(out index)`。回傳 true 就 `Start()` 下一輪，`index` 是從 0 起算的第幾次；回傳 false 表示整段結束。每個序列開始前呼叫 `Reset()`。`TryResolve` 不觸發事件，適合執行期密集呼叫；需要事件時改用 `Resolve()`。VCP 的思考提示是已驗證的範例：[SequentialChatRequestData](file:///W:/UnityProject/Virtual-Chat-Partner/Assets/Scripts/Request/SequentialChatRequestData.cs)。

### 單次計時的執行資料

- **Timer 元件保留設定和 Inspector 事件接線。** 同一個元件每次 `Start()` 開始一輪新計時，沿用原有接線。每輪的時間、進度和等待狀態屬於該輪。
- **每輪可獨立清理。** 完成或取消時，解除該輪的執行參考和回呼。`Wait` 與延後執行的回呼綁定到建立時的那一輪（已實作）。驗收時讓舊 `Wait` 在新一輪開始後再次輪詢，並讓完成事件立即呼叫 `Start()`，確認舊的輪詢、回呼或清理都碰不到新一輪。
- **預留接 `Recycler` 的能力。** 單次執行資料有明確的初始化與清理流程，可以獨立借還。先以一般建立與清理驗證行為，等實際量到短命計時工作的配置或 GC 成本，再評估由 `Recycler` 管理。這一項不在本卡的改接與退役範圍內。

### 退役後保持不變的部分

只用單次計時的消費端靠這些名稱與行為運作，退役時不能動：

- 序列化欄位名：Timer 的 `Delay`、`Duration`、`_tickMode`、`_useUnscaledTime`；`Behaviours.Timer` 的 `timer` 與 `_Completed`；`TimerEvent` 的 `_Completed` 與 `_Update`。
- `_Completed` 的事件型別（帶一個 Timer 參數）與 `Behaviours.Timer` 的腳本 GUID。
- `Behaviours.Timer` 啟用時自動開始（`OnEnable` 呼叫 `Start()`）、`Stop(bool)`、公開的 `Start()`。
- `Timer.ISource`、`Timer.Scaled`、`Timer.Unscaled`，以及 `Waiting()`、`Update`、`Completed`、`normalized`、`time`、`duration`、`delay`、`useUnscaledTime`、`IsCompleted`、`Tick()`。

蹦火有三支 Editor 工具以字串讀取 `_Completed` 與 `timer.Duration`，並有多筆 Prefab 覆寫落在 `_Completed` 上，見[受影響的專案](#受影響的專案)。

### 退役時移除的部分

| 位置 | 移除 |
|---|---|
| Core `Timer` | `RepeatCount`／`repeatCount`、`RepeatType`／`repeatType`、`repeatCounter`、`IsRepeatComplete`、`IsCompleting`、`timeElapsed`、`StopRepeat()`、`Repeated`、`FinalRepetition`、`OnRepeat()`、`OnFinalRepetition()`，以及 `Tick()` 內的重複分支 |
| Core `TimerEvent` | `_Repeated`、`_FinalRepetition` |
| common `Behaviours.Timer` | `_Repeated`、`_FinalRepetition` |

改 Core 需要使用者授權，動手前先取得。Core 是預先編譯的單一 DLL，退役後要在 6000.3.9f1 與 6000.6.0f1 兩個編輯器都確認可載入。

## 受影響的專案

2026-12-27 以文字搜尋盤點共用程式與 `W:/UnityProject` 下的專案，涵蓋 C#、Scene、Prefab、資產、Prefab 覆寫與 UnityEvent 接線。結果沒有開 Unity 載入核對，改接前用 [Unity agent 操作](../.agents/skills/unity-agent-operations/SKILL.md) 的匯出工具覆核該專案。

### 需要動作

| 專案 | 位置 | 現況 | 要做的事 |
|---|---|---|---|
| VCP | `Assets/Scene/vcp_AudioClient.unity` 的 `characterplatform`（`Behaviours.Timer`） | 每 15 秒、`RepeatCount = -1`，`_Repeated` 呼叫 `CharacterOption.TryPlay`。場景在建置清單中但停用。同場景的語音事件用啟用／停用這個元件來開關閒置動作。 | 改成場景接線。見 [Requirements.Virtual-Chat-Partner](Requirements.Virtual-Chat-Partner.md)。 |
| VCP | `Assets/Scripts/Request/SequentialChatRequestData.cs:43` | `ThinkingTimer.repeatCount = 0;`。重複已改由 Repeater 負責，這一行只是把舊資料歸零。 | 退役前刪除這一行，否則移除成員後無法編譯。 |
| MotionGen | `Assets/Test/test.unity` 的 `GameObject`（`Behaviours.Timer`） | 每輪 1 秒、`RepeatCount = 2`，三個事件各自呼叫 `Log`。場景不在建置清單。套件以 git 網址鎖定在舊版，更新套件後才會受影響。 | 這是用來核對內建重複的測試場景。更新套件後重複設定會被丟棄，場景只跑一輪。要保留三輪測試時依[資料對照](#資料場景prefab)改接。 |

VCP 另有一份未納入版控的 `Assets/Test/testWebGL.unity`，內含 `ThinkingTimer`（`RepeatCount = -1`），看起來是舊格式的殘留，未以 Unity 核對是否還會被讀入。是否保留由 VCP 決定。

### 已經改接

| 專案 | 位置 | 現況 |
|---|---|---|
| KFC | `Assets/Scenes/A005.unity` 的 `TentacleTrap` | 單次 5 秒 Timer 加場景內嵌的 `RepeaterObject`（`count = -1`）。專案內兩個序列化 Timer 的 `RepeatCount` 都是 0，沒有程式使用重複成員。 |
| VCP | `sequential` 請求的思考提示 | 完成回呼裡用 `RepeaterObject.TryResolve` 計次後再啟動。 |

KFC 的 `Assets/Editor/Inspector/RouteTracerEditor.cs:28-33` 有一段註解掉的程式提到 `repeatCounter` 與 `repeatCount`，不影響編譯。

### 只用單次，不需要改

| 專案 | 使用情形 |
|---|---|
| 蹦火（BonghuoVR） | 11 個 `Behaviours.Timer`，`RepeatCount` 全為 0，重複事件全空。靠完成事件、`Stop(false)` 與重新啟用來運作。Editor 工具 `FishingScoopSetup`、`FishingCatchStartOnTimer`、`FishingSpawnOnTimeline` 以字串讀 `_Completed` 與 `timer.Duration`。 |
| KFC 其餘程式 | `FX_SpriteRendererReceiver`、`LineDrawerEnhance`、`KFC_CameraController` 只用單次成員。 |
| VCP 其餘程式與資料 | 表情、眨眼、提醒與請求流程只用單次成員；其餘 14 個序列化 Timer 的 `RepeatCount` 為 0。 |
| Yu5h1LibTest | 專案自己的程式與資產沒有使用 Timer。 |
| 共用程式 | `UI_DialogBase`、`UI_TextPerformance`、Combat-Aesthetics 的 `RouteTracer`、`FadeSpriteRenderer`、`TimerEventHandler` 只用單次成員。`UnityTweenRunner`、`SpriteFramePlayer`、`TextureSequenceDriver`、`TextureSheetDriver`、`FrameStepResolver` 只用時間來源。 |

HealthAI 與 `W:/UnityProject` 下其餘專案沒有引用 Yu5h1Lib 套件。

## 專案改接方式

### 程式（C#）

| 舊寫法 | 新寫法 |
|---|---|
| `timer.repeatCount = N`（N 不為 0） | 另外持有一個 `Repeater`，`count = N`。意義相同：首輪之外再跑 N 輪，`-1` 為一直重複。 |
| `timer.repeatCount = 0` | 刪除。 |
| `timer.Repeated += handler` | `timer.Completed += handler`。handler 開頭先 `if (!repeater.TryResolve(out var index)) return;`，接著 `timer.Start()`，再做原本每次重複要做的事。 |
| 讀 `timer.repeatCounter` | 用 `TryResolve` 給的 `index + 1`，或讀 `repeater.current`。 |
| `timer.FinalRepetition += handler` | 走事件路徑時訂閱 `repeater.Resolved`；走 `TryResolve` 時在成功後檢查 `repeater.IsResolved`。 |
| `timer.Completed`（原意是整段結束） | `Completed` 回呼裡 `TryResolve` 回傳 false 的那一次。 |
| 開始新的一段 | `repeater.Reset()` 之後 `timer.Start()`。 |
| `timer.IsRepeatComplete` | `repeater.IsResolved`。 |

`timeElapsed`、`StopRepeat()`、`IsCompleting`、`repeatType` 與覆寫 `OnRepeat()`／`OnFinalRepetition()` 在所有專案都沒有使用者，退役時不提供對應寫法。

### 資料（場景、Prefab）

| 舊資料 | 新資料 |
|---|---|
| `RepeatCount: 0` | 不動。 |
| `RepeatCount: N` 或 `-1` | Timer 的 `RepeatCount` 改為 0。建立場景內嵌的 `RepeaterObject`，`count` 填原值。 |
| （新增） | Timer 的 `_Completed` 加一筆呼叫 `RepeaterObject.Resolve()`；`RepeaterObject` 的 `_resolving` 加一筆呼叫 Timer 的啟動方法（`Behaviours.Timer.Start()`，或自訂元件的對應方法）。 |
| `_Repeated` 上的呼叫 | 搬到 `RepeaterObject` 的 `_resolving`，呼叫次數與原本相同。每輪結束都要做的事（含最後一輪）改放 Timer 的 `_Completed`。一直重複時兩者沒有差別。 |
| `_FinalRepetition` 上的呼叫 | 搬到 `RepeaterObject` 的 `_resolved`。 |
| `_Completed` 上的呼叫（原意是整段結束才做） | 一直重複時原本就不會觸發，不動。有限次數見[已知限制](#已知限制)。 |

資料由 Unity 改寫：在 Inspector 手動改，或寫可重跑的 Editor 腳本（先列出變更、再套用），做法見 [Unity agent 操作](../.agents/skills/unity-agent-operations/SKILL.md)。不直接編輯場景文字檔：KFC `b8637af` 改接 A005 時把元件的文字插進另一個物件中間，場景結構損壞，到 2026-12-26 才發現並修復（KFC `a492abb`）。

### 改接後不同的行為

| 項目 | 內建重複 | 單次 Timer 加 Repeater |
|---|---|---|
| 延遲（`Delay`） | 只在第一輪前等一次。 | 每一輪啟動前都會等。盤點到的重複 Timer 延遲都是 0。 |
| 最後一次重複的通知順序 | 先 `_FinalRepetition`，再 `_Repeated`。 | 先 `_resolving`（含再啟動），再 `_resolved`。 |
| 等待物件（`Waiting()`） | 一個 `Wait` 等到所有重複結束。 | 每輪是新的一輪，`Wait` 在該輪結束時結束。每次啟動後重新取得。 |
| `IsCompleted` | 所有重複結束才為 true。 | 每輪結束時為 true，再啟動後回到 false。 |
| 完成事件 | 整段結束觸發一次。 | 每輪結束都觸發。 |

### 已知限制

有限次數的重複在純場景接線下有兩件事做不到，用程式接線則沒有這個問題：

- 沒有「整段結束才觸發一次」的事件。完成事件每輪都觸發，最後一輪的 `Resolve()` 不計次，也不發通知。
- `Behaviours.Timer` 重新啟用時不會重置 `RepeaterObject`，次數會接著算。KFC 的 `TentacleTrap` 是在自己的 `OnEnable` 裡重置。

目前正式內容沒有這種用法：實際的重複都是一直重複，有限次數只出現在 MotionGen 的測試場景。出現實際需要時再補。

## 決策理由與替代方案

- **Timer 不繼承 `Resolver<T>`。** 繼承後序列化事件名會變成 `resolved`，與 Timer 既有的 `completed` 語意衝突。Timer 是 Repeater 的使用者，兩者各自獨立。
- **次數的定義沿用舊值。** `Repeater.count` 接在「完成後再啟動」的位置時，就是可再啟動的次數，與 `RepeatCount` 相同，資料可以直接搬。[KFC 計時與 Tween 接線](Tween-Unity-Validation.md#kfc-計時與-tween-接線) 以 `count = 2` 驗證共跑三輪。
- **`_resolving` 與 `_resolved` 在最後一次計次時都會觸發。** 這是 Resolver 的既定行為（2026-06-12 定案），重新開始靠 `Reset()`。
- **舊序列化資料用改接處理，不留相容欄位。** 盤點後仍帶重複設定的資料只有兩處（VCP、MotionGen 各一），逐一改接比在 Core 留一份隱藏欄位單純。
- **內建重複保留到消費端都改接並驗收。** 退役前確認 C# 呼叫、Scene、Prefab、實例覆寫與 UnityEvent 都沒有殘留。

## 驗收

### 待改接

| 使用點 | 原有行為 | 改接後的驗收條件 |
|---|---|---|
| VCP `vcp_AudioClient.unity` 的 `characterplatform` | 每 15 秒透過 `_Repeated` 呼叫同物件的 `CharacterOption.TryPlay`，一直重複。 | 每滿 15 秒呼叫一次 `TryPlay`，沿用原有參數。語音開始時停用後不再呼叫，語音結束重新啟用後從頭計時 15 秒。 |
| MotionGen `test.unity`（要保留時） | 每輪 1 秒共三輪。前兩輪結束各觸發一次 `_Repeated`，第二輪結束時先觸發 `_FinalRepetition`，第三輪結束觸發 `_Completed`。 | 共跑三輪後停止。`_resolving` 觸發兩次，`_resolved` 在第二次時觸發一次。 |

### 已通過

| 使用點 | 驗收結果 |
|---|---|
| KFC `A005.unity` 的 `TentacleTrap` | 2026-11-17：每滿 5 秒呼叫一次 `Cast()`，停用後停止，重新啟用後 Timer 與 Repeater 從頭開始。[驗證紀錄](file:///W:/UnityProject/KFC/Documentation/TentacleTrap-Validation.md) |
| VCP `sequential` 請求的思考提示 | 2026-11-17：每秒計次並保留原顯示條件，請求結束後停止，下一次請求從零開始。[驗證紀錄](file:///W:/UnityProject/Virtual-Chat-Partner/Documentation/ThinkingTimer-Validation.md) |
| 三輪與事件順序、舊 `Wait` 的隔離 | 2026-11-17：[KFC 計時與 Tween 接線](Tween-Unity-Validation.md#kfc-計時與-tween-接線)。MotionGen 另以隔離驗證確認三輪、事件順序與舊 `Wait` 的隔離，原場景接線未改。 |

### 退役

1. 重新盤點：各專案的程式沒有讀寫[退役時移除的部分](#退役時移除的部分)，序列化資料沒有非 0 的 `RepeatCount`，`_Repeated` 與 `_FinalRepetition` 沒有接線。
2. 移除後 Core 在 6000.3.9f1 與 6000.6.0f1 都能編譯並載入。
3. KFC、VCP、蹦火編譯通過。蹦火的三支 Editor 工具仍能找到 `_Completed` 與 `timer.Duration`，`_Completed` 上的 Prefab 覆寫仍在。
4. 已通過的使用點重跑一次，結果與上表相同。

## 尚未決定

無。
