# Timer 重構計畫（計時、重複與套用各司其職）

> Task ID: timer-refactor

> 狀態：設計已全部定案（2026-12-31），改接已完成：進度輸出、接續、`Stop(true)` 修正、元件版 Repeater、Driver 的進度入口、VCP 與 KFC 改接、內建重複的退役、`SpriteFramePlayer` 時鐘的移除與 `DOSpriteAnimation` 的刪除。提交在本機尚未推送；執行檔與實際畫面尚待使用者測試。
>
> 本文件擁有時間、重複與影格換算的分工，Timer 的修正與退役，以及受影響專案的盤點與改接方式。Repeater 與 Resolver 家族的設計在 [原子組件](../.agents/plans/AtomicComponents.md)，補間的播放控制與 KFC `DOSpriteAnimation` 的遷移條件在 [TweenBehaviour 遷移計畫](TweenBehaviour-Migration-Plan.md)，進度在 [Timer 任務卡](../report.json)。

## 系統階層與關係

```text
Yu5h1Lib
├─ DotNet Core：Resolvers
│  └─ Repeater：還要不要再來一次，只管次數
├─ Unity Core
│  ├─ Timer.ISource：時間怎麼流動（scaled／unscaled）
│  ├─ Timer：跑一輪，給出進度與結束通知
│  └─ TimerEvent：Timer 加上 Inspector 可接的事件
└─ UnityExtension
   ├─ common
   │  ├─ Behaviours.Timer：掛在物件上的 Timer
   │  ├─ Repeater 的元件版與 SO 版 RepeaterObject
   │  ├─ FrameStepResolver：換算成第幾格
   │  └─ MaterialController → 材質 Driver：把進度或時間換成材質內容
   └─ Animation
      └─ SpriteFramePlayer：依進度換 Image／SpriteRenderer 的圖

換圖：Timer ──進度 0→1──→ SpriteFramePlayer → Image／SpriteRenderer
材質：Timer ──進度 0→1──→ MaterialController → 材質 Driver → 材質
      沒有終點的材質循環由 MaterialController 提供時間
重複：Timer 結束 → Repeater ──還有次數──→ 再啟動 Timer
                          └─全部播完──→ 回收或後續流程
```

箭頭由場景接線或消費端程式接起來，各元件互不引用。

## 摘要

每個元件只做一件事：Timer 跑一輪，Repeater 決定要不要再來一次，Resolver 把進度換算成值，Driver 把值套用到目標。Timer 原本兼管重複次數，消費端改接後已於 2026-12-31 移除。逐格換圖、材質動畫與一般倒數都用同一組元件組合，不各自實作播放一次、循環或結束事件。

## 問題與目標

**問題**

- Timer 把計時與重複次數綁在一起。只想計一輪的消費端也帶著重複的欄位、事件與狀態；想重複別的東西（觸發次數、抽選次數）的消費端又用不到這份計數。
- 重複次數已有獨立的 `Repeater`，觸發事件（`PhysicsEventBase`）已經用它計次。Timer 留著自己的一份，同一件事有兩套寫法。
- 逐格換圖的 `SpriteFramePlayer` 只會循環，沒有結束通知。若在它身上補播放次數與結束事件，就會出現第三套計時與計次。`Unity2DActionGame` 自製的 `SpriteAnimation` 有 28 處（19 處播一次、9 處循環），可見播一次與循環都是常見需求。
- Timer 的進度送不到換圖或材質端：掛在物件上的 Timer 不對外提供進度，完成的那一刻也不通知進度到 1。
- `Repeater` 的 Unity 版只有 ScriptableObject（SO）形式。場景內嵌的 SO 不存進 Prefab，所以「Timer 加 Repeater 加 Driver」無法整組做成 Prefab。

**目標**

1. Timer、`TimerEvent` 與 `Behaviours.Timer` 只提供單次計時，不再有重複相關的欄位、事件與成員。
2. 需要重複的消費端都改成「單次 Timer 加 Repeater」，行為與改接前一致。
3. 只用單次計時的消費端不需要改程式，行為不變，場景與 Prefab 資料不遺失。
4. 在 Inspector 就能把 Timer、Repeater 與 Driver 接成播一次、播 N 次或一直循環，整組可以存成 Prefab。

**非目標**

- 補間的暫停、反播與往返由 Tween 的 runner 管理，見 [TweenBehaviour 遷移計畫 § 責任與相容性](TweenBehaviour-Migration-Plan.md#責任與相容性)。
- `Unity2DActionGame` 是否改用 Yu5h1Lib 尚未決定，這裡只引用它的需求，不列入改接。

**完成時看得到的結果**

- 各專案的程式與序列化資料裡找不到內建重複的使用（`RepeatCount` 非 0、`_Repeated`／`_FinalRepetition` 有接線、程式讀寫重複成員）。
- Core 與 common 移除重複成員後，KFC、VCP、蹦火都能編譯，[驗收表](#驗收)的場景行為與改接前相同。
- 一組逐格圖片播一次後觸發一次結束事件，最後一格有顯示出來；同一組元件改 Repeater 的次數就變成 N 次或一直循環。

## 現況

| 項目 | 狀態 |
|---|---|
| `Repeater`、`RepeaterObject` | 已存在。[Repeater](../../../DotNet/Source/Resolvers/Repeater.cs) · [RepeaterObject](../Packages/common/Runtime/Resolver/RepeaterObject.cs) |
| 等待物件綁定單一輪 | 已實作（Core `799c47c`）。每次 `Start()` 是新的一輪，舊的 `Wait` 碰不到新一輪。 |
| KFC A005 陷阱 | 已改接（KFC `b8637af`，2026-11-17）。[驗證紀錄](file:///W:/UnityProject/KFC/Documentation/TentacleTrap-Validation.md) |
| VCP 思考提示 | 已改接（VCP `cfa8249`，2026-11-17）。[驗證紀錄](file:///W:/UnityProject/Virtual-Chat-Partner/Documentation/ThinkingTimer-Validation.md) |
| VCP `vcp_AudioClient` 的閒置動作 | 已改接（VCP `9afec02`，2026-12-31）。場景的寫入方式見[改接時的場景存檔](#改接時的場景存檔)。 |
| VCP 重複次數的寫入 | 已刪除（VCP `cc22459`），VCP 編譯通過。 |
| Timer 內建重複 | 已移除（Core `cd5f203`、UnityExtension `b00291d`，2026-12-31）。[Timer](../../Core/Runtime/Source/Timer.cs) · [TimerEvent](../../Core/Runtime/Source/TimerEvent.cs) · [Behaviours.Timer](../Packages/common/Runtime/Animation/Timer.cs) |
| 進度輸出、接續、`Stop(true)` | 已實作（Core `5b6f68d`、UnityExtension `50797b4`）。 |
| 元件版 `Repeater` | 已實作。[Repeater](../Packages/common/Runtime/Resolver/Repeater.cs) |
| Driver 層 | `SpriteFramePlayer` 與 `MaterialController` 能收進度，材質 Driver 只收數值。`SpriteFramePlayer` 加了進度曲線（UnityExtension `fadc795`），時鐘已移除（`4b7dd6a`）。見 [換圖與材質](#換圖與材質)。 |
| KFC 逐格換圖 | 已改接（KFC `ea334b6`，2026-12-31），`DOSpriteAnimation` 已刪除（UnityExtension `3d98ec0`）。見[已通過](#已通過)。 |
| 批次驗證 | 2026-12-31 在 6000.6.0f1 與 6000.3.9f1 以隔離專案的 PlayMode 測試通過[下列項目](#進度元件版-repeater-與-driver)。測試專案是暫時的，套件內沒有 Timer 與 Repeater 的測試。 |

## 設計

### 責任分工

| 元件 | 只負責 | 不該知道 |
|---|---|---|
| 時間來源（`Timer.ISource`） | 時間怎麼流動（scaled／unscaled） | 誰在用 |
| Timer | 一輪的延遲、長度、進度 0→1 與結束通知。每次 `Start()` 開始新的一輪。 | 次數、圖片 |
| Repeater | 還要不要再來一次。`count` = N 表示首輪之外再 N 次，小於 0 表示一直循環。 | 時間 |
| Resolver | 把進度或時間換算成值，例如第幾格 | 目標是什麼 |
| Driver（`SpriteFramePlayer`、`MaterialController` 與材質 Driver） | 把收到的進度或影格套用到自己持有的目標（換圖、改材質） | 時間從哪來、Timer 與 Repeater 是否存在 |
| 消費端 | 用場景接線或程式把上面幾個接起來，決定何時開始新的一段 | |

次數與循環一律由 Repeater 負責，其他元件不另外提供循環選項。常見組合：

| 需求 | 組合 |
|---|---|
| 播一次後回收 | Timer 的進度 → Driver；Timer 結束 → 回收 |
| 播 N 次或一直循環 | 同上，另由 Timer 結束 → Repeater → 再啟動 Timer；全部播完 → 回收 |
| 沒有終點的材質循環（水流、火焰） | `MaterialController` 提供時間，材質 Driver 依時間與 fps 連續播放，不用 Timer |
| 手動指定影格 | 事件直接呼叫 `SpriteFramePlayer` 的 `SetSprite(int)` 或 `MaterialController` 的 `SetFrame(int)`，例如 KFC 齒輪按鈕的 `SetSprite(0/1)` |

### 場景接線（Inspector）

1. Timer 的完成事件（`_Completed`）呼叫 `RepeaterObject.Resolve()`。
2. `RepeaterObject` 的 `_resolving`（每成功計一次就觸發）呼叫 Timer 的啟動方法，開始下一輪。
3. `RepeaterObject` 的 `_resolved` 在最後一次成功計次時觸發，表示可再啟動的次數已用完。最後一輪跑完時，Timer 的完成事件照常觸發，這時 `Resolve()` 不再計次，也就不再啟動。

已改接的場景用內嵌的 `RepeaterObject`。KFC A005 是已驗證的範例：[TentacleTrap](file:///W:/UnityProject/KFC/Assets/Script/FX/TentacleTrap.cs) 持有一個 `TimerEvent` 與一個 `RepeaterObject`，啟用時重置次數並啟動，停用時停止。新的接線用哪一種見下一節。

### 元件版 Repeater

型別是 `Yu5h1Lib.Behaviours.Repeater`，與 `Behaviours.Timer` 成對。先不抽出各種 Resolver 共用的元件基底，其他 Resolver 目前沒有元件版的需求。

`RepeaterObject` 是 SO。內嵌的 SO 靠場景序列化保存，每個場景物件各有一份；SO 的子資產只放在 SO 主資產底下，內嵌的 SO 不存進 Prefab。要把「Timer 加 Repeater 加 Driver」整組存成 Prefab，Repeater 必須是掛在物件上的 MonoBehaviour 版。

獨立的 `RepeaterObject` 資產檔被多處引用時共用同一份次數，這是刻意的全域共享（見 [原子組件](../.agents/plans/AtomicComponents.md)），維持不變。

它與 `RepeaterObject` 使用同一個 Core `Repeater` 與相同的 `Resolve()`、`_resolving`、`_resolved`，另外負責兩件 SO 版做不到的事（「全部播完」的事件是 `_finished`）：

- **重新啟用時重置次數。** 與 Timer 掛在同一個物件上，物件停用再啟用後，計時與次數都從頭開始。沒有經過停用就要重新開始一段時，由呼叫端先呼叫 `Reset()`。
- **全部播完時通知一次。** 最後一輪結束時 Timer 照常呼叫 `Resolve()`，這時已沒有次數，元件發出「全部播完」。`count` = 0 時首輪結束就發出；一直循環時不會發出；同一段只發一次，重置後才會再發。

| 使用情形 | 用哪一種 |
|---|---|
| Prefab、有限次數、需要重新啟用時從頭開始 | 元件版 |
| 程式內部自己計次 | 直接用 Core 的 `Repeater` 欄位 |
| 刻意讓多處共用同一份次數 | 獨立的 `RepeaterObject` 資產檔 |
| 已改接的場景內嵌 `RepeaterObject` | 維持不動 |

同名的型別可以並存。2026-12-31 在 Unity 6000.6.0f1 以批次模式用暫時檔實測，寫入後另開一次編輯器讀回：

- Core `Repeater`、元件版 `Repeater` 與 `RepeaterObject` 三者並存，Prefab 讀回的型別與 `count` 正確。
- 同一個 Prefab 的兩個實例次數互不影響。
- Prefab 引用未存檔的內嵌 SO 時，存檔後引用是 null。

6000.3.9f1 之後由批次測試涵蓋；執行檔尚未測，列在[驗收](#進度元件版-repeater-與-driver)。程式同時 `using Yu5h1Lib` 與 `using Yu5h1Lib.Behaviours` 時名稱會有歧義，需要別名，與 `Behaviours.Timer` 現況相同。

### 換圖與材質

**誰持有目標，誰收進度。** 換圖與改材質是兩條分開的路：

| 目標 | 路徑 |
|---|---|
| `Image`／`SpriteRenderer` 的圖 | `Behaviours.Timer` 的進度 → `SpriteFramePlayer` → 換圖。不經過 `MaterialController`。 |
| 材質的貼圖或 UV | `Behaviours.Timer` 的進度 → `MaterialController` → 材質 Driver → 材質。沒有終點的循環由 `MaterialController` 提供時間。 |

收進度的方法是 `SpriteFramePlayer.SetProgress(float)` 與 `MaterialController.SetProgress(float)`。收到進度後自動播放停止；`MaterialController.SetFrame(int)` 相同，否則[常見組合](#責任分工)的手動指定影格會在下一次更新被蓋掉，2026-12-31 盤點沒有既有接線或程式依賴舊行為。`MaterialController` 在 `SetDriver` 之後回到自動播放。自行帶入縮放時間的 `MaterialDriver.Drive(materials)` 只剩 KFC 的測試腳本使用，腳本改為傳入時間後已移除（UnityExtension `4b7dd6a`）。

兩端都不引用 Timer，只收數值。有三個現成的理由：`TextureScrollDriver` 是連續捲動，沒有終點；KFC 齒輪按鈕由事件手動指定影格，沒有計時；補間的暫停與反播由 runner 管理，進度不一定來自 Timer。材質 Driver 又是可被多個物件共用的資產，不能保存某一輪的計時狀態。

**速度只有一個主人。**

| 情形 | 誰決定速度 | 影格怎麼算 |
|---|---|---|
| 換圖 | Timer 的秒數 | 由進度換算：進度先經過 `SpriteFramePlayer` 的進度曲線（預設直線），再 × 格數取整，算出的值到 1 時停在最後一格 |
| 材質，用 Timer 播放 | Timer 的秒數 | 同上 |
| 材質，沒有終點的循環 | `FrameStepResolver` 的 fps | 由經過秒數換算，到底後回到第一格 |

fps 只留給沒有終點的材質循環，換圖不再使用。依進度的換算是 `FrameStepResolver.ResolveProgress`。

下表的「現況」是改動前的行為。表列元件都已照「改成」完成（2026-12-31）。

| 元件 | 現況 | 改成 |
|---|---|---|
| `SpriteFramePlayer` | 自帶時鐘、fps 與循環，沒有結束通知。 | 拿掉時鐘，只負責換圖：收進度，或以 `SetFrame(int)`／`SetSprite(int)` 指定影格。播一次與循環都由 Timer 加 Repeater 控制。 |
| `MaterialController` | 每幀呼叫 `Drive()`。`SetFrame(int)` 指定的影格會在下一次更新被自動播放蓋掉。 | 能收進度並交給材質 Driver，這時不再自動播放。沒有終點的循環由它提供時間。 |
| `TextureSequenceDriver`、`TextureSheetDriver` | `Drive()` 自己讀 `Timer.Scaled.time`，再用 fps 換算。 | 只收數值，能依時間或進度選格。 |
| `TextureScrollDriver` | `Drive()` 直接讀 `Time.time`。 | 只收時間，維持連續捲動。 |

`SpriteFramePlayer` 移除的成員是 `frameStep`、`playOnEnable`、`useUnscaledTime`、`Play()`、`Pause()`、`Stop()` 與 `IsPlaying`。2026-12-31 移除前以文字搜尋盤點 `W:/UnityProject` 各專案與共用套件：

| 成員 | 使用者 |
|---|---|
| 三個序列化欄位 | KFC `Loading.prefab`（6 FPS、自動播放、非縮放）、`Simple.unity` 的 `Loading`（相同設定）與 `Gear`（6 FPS、不自動播放、縮放時間） |
| `Play()`、`Pause()`、`IsPlaying` | 只有 KFC 的測試腳本 `KfcSpriteFrameSample`，它另以反射讀 `elapsedSeconds` |
| `Stop()` | 只有元件自己的 `OnDisable` |
| UnityEvent 接線 | 只有 `Simple.unity` 的 `SetSprite(1)`，保留不變 |

正式內容沒有使用 `Pause()`。測試腳本裡的暫停檢查隨時鐘一起移除。

**進度曲線。** `SpriteFramePlayer.progressCurve` 是一條 `AnimationCurve`，`SetProgress` 先把進度經過它再取格。預設是 0 到 1 的直線，每格在一輪裡佔的時間相同，沒有設定過的元件讀回來就是直線。`SetSprite(int)` 不經過曲線。

加它的原因是「搬到共用元件不能改變專案原本的表現」。原本的 `DOSpriteAnimation` 用 `RoundToInt` 把補間值取成影格索引，再加上緩動，每格的時間並不相等。把進度換算成值屬於 Driver 可以做的事，寫法比照 common 的 `LightAddon.intensityCurve`。由派工的主 session 在 2026-12-31 決定。要調整節奏就在該物件的 Inspector 改曲線。

| KFC 使用點 | 原版換算（`p` 是一輪的進度） | 曲線 |
|---|---|---|
| `Start.unity` 的流星（6 張，最後一張是空的） | `e = OutCirc(p)`，索引 `RoundToInt(-1 + 6e)`，即 `floor(6 × (e − 1/12))` | `OutCirc(p) − 1/12`。OutCirc 起點斜率無限大，取樣 23 個 key，格子切換點正好落在 key 上。 |
| `繪製提示1_結果`（10 張） | 索引 `RoundToInt(9p)`，即 `floor(10 × (0.05 + 0.9p))`：頭尾各 1/6 秒，中間各 1/3 秒 | 0.05 到 0.95 的直線 |
| `OldMan`（7 張） | 第一圈第一張 3/14 秒，之後每張 1/7 秒 | 直線。每張 1/7 秒，不重現第一圈與固定的 1/14 秒相位差。 |

沒有採用的做法：把圖片清單展開成不等長（只能解 `繪製提示1_結果`，流星的緩動仍重現不了）、接受差異、在元件上另做緩動型別。`MaterialController` 沒有使用者需要曲線，先不加。

### Timer 要補的地方

2026-12-30 讀程式確認，未執行驗證。`Stop(true)` 與保留零頭要改 Core，**動手前要先取得使用者授權**；進度輸出只改 common 的 `Behaviours.Timer`。只用單次計時的消費端行為不能因此改變。

| 問題 | 現在的行為 | 修正要達到的結果 |
|---|---|---|
| 完成時不通知進度 | 完成的那一次 `Tick()` 只發 `Completed`，不發 `Update`。最後一次收到的進度小於 1；單格時間比一次更新還短時，最後一格不會顯示。另外，那一刻的 `normalized` 可能大於 1，長度為 0 時則是 0。 | 由 `Behaviours.Timer` 在完成事件之前先送出剛好為 1 的進度，進度一律落在 0 到 1。Core 的 `Update` 不變。 |
| `Stop(true)` 沒有效果 | 預設的 `TimeStamp` 模式下，下一次 `Tick()` 重算 `time`，蓋掉 `Stop()` 設的值，計時照原本的長度跑完。`Cumulative` 模式則會在下一次 `Tick()` 完成。 | 兩種模式一致：下一次 `Tick()` 完成並通知。`Stop(false)` 維持立即停止、不通知。 |
| 再啟動時丟掉零頭 | 每輪以當下時間重新起算，超出長度的部分被丟掉，內建重複與 `Start()` 都是如此。KFC A005 設定 5 秒，實測間隔 5.020 秒。輪長越短，累積誤差的比例越大。 | 由 Repeater 接續的下一輪把零頭算進去，長時間平均等於設定的長度。停頓超過一輪時不補跑，只保留不足一輪的零頭。 |
| 沒有對外的進度 | `Behaviours.Timer` 的計時器是私有欄位，也沒有進度事件。`TimerEvent` 的 `_Update` 傳出整個 Timer，接收端得認識 Timer。 | `Behaviours.Timer` 以 `UnityEvent<float>` 每幀送出進度數值（0 到 1）。 |

實作的名稱：進度事件是 `Behaviours.Timer` 的 `_Progressed`，接續入口是 Core `Timer.Continue()` 與 `Behaviours.Timer.Continue()`。上一輪不是跑滿長度結束時（`Stop`、重新啟用、尚未完成），`Continue()` 與 `Start()` 相同。

設計限制：

- **`Stop(true)` 不在呼叫當下直接完成。** VCP 在請求結束時呼叫 `Stop()`，當下若立刻發出完成，思考提示會再計一次、重新啟動並改寫對話框文字。`TimerEventHandler` 停用時也會呼叫 `Stop()`，當下完成會讓事件在停用時觸發。改成下一次 `Tick()` 完成則兩處都不受影響，因為之後不再推進。這也是 `Cumulative` 模式現有的行為。
- **進度 1 不由 Core 補發。** 訂閱 Core `Update` 的有 VCP `vcpAnimationController`（表情淡入）、KFC `FX_SpriteRendererReceiver`（特效強度）、Combat-Aesthetics `RouteTracer`（沿路徑移動）與 VCP `BlinkController`（眨眼流程目前沒有啟動）。補發會讓它們多收到一次終點值而改變表現，所以只在 `Behaviours.Timer` 送出。
- **不補跑錯過的輪數。** 卡頓、載入停住、切到背景再回來都適用，避免完成事件連續觸發。
- **接續與重新開始分開。** `Start()` 維持從當下時間重新起算。`RouteTracer` 與 VCP 思考提示都在完成回呼裡呼叫 `Start()`，零頭若算在 `Start()` 上會改變它們的節奏。接續下一輪另有入口，消費端要明確改接才會生效。

受影響的使用點：

| 修正 | 使用點 | 影響 |
|---|---|---|
| 完成時送出進度 1 | 沒有。只有接上新進度事件的消費端會收到。 | 不變。 |
| `Stop(true)` 生效 | VCP `ChatRequest.cs:209`、Combat-Aesthetics `TimerEventHandler`。`Behaviours.Timer.Stop()` 沒有場景接線使用。 | 依上面的設計限制，兩處都不變。 |
| 接續保留零頭 | 沒有。改用新入口的消費端才會改變，第一個是 KFC 讀取圖示。 | 不變。 |

蹦火不受這三項影響：它的程式只用 `Stop(false)`，沒有訂閱 `Update`，也沒有在完成時接續下一輪。

### 程式接線（C#）

在 Timer 的 `Completed` 回呼裡呼叫 `Repeater.TryResolve(out index)`。回傳 true 就 `Start()` 下一輪，`index` 是從 0 起算的第幾次；回傳 false 表示整段結束。每段開始前呼叫 `Reset()`。`TryResolve` 不觸發事件，適合執行期密集呼叫；需要事件時改用 `Resolve()`。VCP 的思考提示是已驗證的範例：[SequentialChatRequestData](file:///W:/UnityProject/Virtual-Chat-Partner/Assets/Scripts/Request/SequentialChatRequestData.cs)。

### 單次計時的執行資料

- **Timer 元件保留設定和 Inspector 事件接線。** 同一個元件每次 `Start()` 開始一輪新計時，沿用原有接線。每輪的時間、進度和等待狀態屬於該輪。
- **每輪可獨立清理。** 完成或取消時，解除該輪的執行參考和回呼。`Wait` 與延後執行的回呼綁定到建立時的那一輪（已實作）。驗收時讓舊 `Wait` 在新一輪開始後再次輪詢，並讓完成事件立即呼叫 `Start()`，確認舊的輪詢、回呼或清理都碰不到新一輪。
- **預留接 `Recycler` 的能力。** 單次執行資料有明確的初始化與清理流程，可以獨立借還。先以一般建立與清理驗證行為，等實際量到短命計時工作的配置或 GC 成本，再評估由 `Recycler` 管理。這一項不在本卡的改接與退役範圍內。

### 退役後保持不變的部分

只用單次計時的消費端靠這些名稱與行為運作，補正與退役時都不能動：

- 序列化欄位名：Timer 的 `Delay`、`Duration`、`_tickMode`、`_useUnscaledTime`；`Behaviours.Timer` 的 `timer` 與 `_Completed`；`TimerEvent` 的 `_Completed` 與 `_Update`。
- `_Completed` 的事件型別（帶一個 Timer 參數）與 `Behaviours.Timer` 的腳本 GUID。
- `Behaviours.Timer` 啟用時自動開始（`OnEnable` 呼叫 `Start()`）、`Stop(bool)`、公開的 `Start()`。
- `Timer.ISource`、`Timer.Scaled`、`Timer.Unscaled`，以及 `Waiting()`、`Update`、`Completed`、`normalized`、`time`、`duration`、`delay`、`useUnscaledTime`、`IsCompleted`、`Tick()`。

蹦火有三支 Editor 工具以字串讀取 `_Completed` 與 `timer.Duration`，並有多筆 Prefab 覆寫落在 `_Completed` 上，見[受影響的專案](#受影響的專案)。

Driver 層同樣保留：`FrameStepResolver` 的 `fps`、材質 Driver 的序列化欄位、`SetFrame(int)` 與 `SpriteFramePlayer.SetSprite(int)` 的方法簽章、`SpriteFramePlayer` 的 `sprites` 與腳本 GUID，以及材質不接 Timer 時的自動循環。`SpriteFramePlayer` 的時鐘不在此列，見[換圖與材質](#換圖與材質)。

### 退役時移除的部分

| 位置 | 移除 |
|---|---|
| Core `Timer` | `RepeatCount`／`repeatCount`、`RepeatType`／`repeatType`、`repeatCounter`、`IsRepeatComplete`、`IsCompleting`、`timeElapsed`、`StopRepeat()`、`Repeated`、`FinalRepetition`、`OnRepeat()`、`OnFinalRepetition()`，以及 `Tick()` 內的重複分支 |
| Core `TimerEvent` | `_Repeated`、`_FinalRepetition` |
| common `Behaviours.Timer` | `_Repeated`、`_FinalRepetition` |

上表的成員已於 2026-12-31 依使用者授權移除（Core `cd5f203`、UnityExtension `b00291d`），要退回就還原這兩個提交並重建 DLL。Core 是預先編譯的單一 DLL，改動後要在 6000.3.9f1 與 6000.6.0f1 兩個編輯器都確認可載入。

## 受影響的專案

2026-12-27 以文字搜尋盤點共用程式與 `W:/UnityProject` 下的專案，涵蓋 C#、Scene、Prefab、資產、Prefab 覆寫與 UnityEvent 接線。結果沒有開 Unity 載入核對，改接前用 [Unity agent 操作](../.agents/skills/unity-agent-operations/SKILL.md) 的匯出工具覆核該專案。

### 需要動作

| 專案 | 位置 | 現況 | 要做的事 |
|---|---|---|---|
| MotionGen | `Assets/Test/test.unity` 的 `GameObject`（`Behaviours.Timer`） | 每輪 1 秒、`RepeatCount = 2`，三個事件各自呼叫 `Log`。場景不在建置清單。套件以 git 網址鎖定在舊版，更新套件後才會受影響。 | 這是原本用來核對內建重複的測試場景。更新套件後重複設定會被丟棄，場景只跑一輪。要保留三輪測試時依[資料對照](#資料場景prefab)改接。 |

VCP 另有一份未納入版控的 `Assets/Test/testWebGL.unity`，內含 `ThinkingTimer`（`RepeatCount = -1`），看起來是舊格式的殘留，未以 Unity 核對是否還會被讀入。是否保留由 VCP 決定。

### 已經改接

| 專案 | 位置 | 現況 |
|---|---|---|
| KFC | `Assets/Scenes/A005.unity` 的 `TentacleTrap` | 單次 5 秒 Timer 加場景內嵌的 `RepeaterObject`（`count = -1`）。專案內兩個序列化 Timer 的 `RepeatCount` 都是 0，沒有程式使用重複成員。 |
| VCP | `sequential` 請求的思考提示 | 完成回呼裡用 `RepeaterObject.TryResolve` 計次後再啟動。歸零舊次數的那一行已刪除（VCP `cc22459`）。 |
| VCP | `Assets/Scene/vcp_AudioClient.unity` 的 `characterplatform` | 單次 15 秒 Timer 加場景內嵌的 `RepeaterObject`（`count = -1`），`_resolving` 呼叫 `Behaviours.Timer.Start()` 與原本的 `CharacterOption.TryPlay`。場景在建置清單中但停用。同場景的語音事件用啟用／停用這個元件來開關閒置動作（VCP `9afec02`）。 |
| KFC | `Assets/Resources/UI/Loading.prefab` 的 `Loading/Loading.../Image` | 1 秒、非縮放的 `Behaviours.Timer`，加 `count = -1` 的元件版 Repeater 與只換圖的 `SpriteFramePlayer`。`Image` 的預設圖改成第一張 `筆00`，啟用的第一幀不再閃出別張。 |
| KFC | `Start.unity` 的流星（2 秒）、`A001.unity` 與 `A001 backup.unity` 的 `OldMan`（1 秒）、上述兩個場景與 `A001 00.unity` 的 `繪製提示1_結果`（3 秒） | 同樣的 Timer、Repeater 與 `SpriteFramePlayer` 組合，縮放時間，曲線見[換圖與材質](#換圖與材質)。 |
| KFC | `gearbutton.prefab` 與 `gearButtonDoor.prefab` | 只有圖片清單的 `SpriteFramePlayer`。`SetSprite(0/1)` 的事件、目標與參數不變，元件的 fileID 沿用。 |
| KFC | `Assets/Test/SpriteFramePlayback/Simple.unity` 與 `Editor/KfcSpriteFrameSample.cs` | 比照改接，暫停與時間軸的檢查移除。這兩個檔案被 KFC 的 `.gitignore` 排除，改動只在本機。 |

KFC 的 `Assets/Editor/Inspector/RouteTracerEditor.cs:28-33` 有一段註解掉的程式提到 `repeatCounter` 與 `repeatCount`，不影響編譯。

### 只用單次，不需要改

| 專案 | 使用情形 |
|---|---|
| 蹦火（BonghuoVR） | 11 個 `Behaviours.Timer`，`RepeatCount` 全為 0，重複事件全空。靠完成事件、`Stop(false)` 與重新啟用來運作。Editor 工具 `FishingScoopSetup`、`FishingCatchStartOnTimer`、`FishingSpawnOnTimeline` 以字串讀 `_Completed` 與 `timer.Duration`。 |
| KFC 其餘程式 | `FX_SpriteRendererReceiver`、`LineDrawerEnhance`、`KFC_CameraController` 只用單次成員。 |
| VCP 其餘程式與資料 | 表情、眨眼、提醒與請求流程只用單次成員；其餘 14 個序列化 Timer 的 `RepeatCount` 為 0。 |
| Yu5h1LibTest | 專案自己的程式與資產沒有使用 Timer。 |
| 共用程式 | `UI_DialogBase`、`UI_TextPerformance`、Combat-Aesthetics 的 `RouteTracer`、`FadeSpriteRenderer`、`TimerEventHandler` 只用單次成員。`UnityTweenRunner`、`TextureSequenceDriver`、`TextureSheetDriver`、`FrameStepResolver` 只用時間來源。 |

2026-12-31 退役前重新盤點時，`Unity2DActionGame` 已引用 `com.yu5h1.common` 與 library 套件，沒有使用 Yu5h1Lib 的 Timer；HealthAI 與 `W:/UnityProject` 下其餘專案沒有引用 Yu5h1Lib 套件。重複成員的使用只剩 MotionGen 與 VCP 未納入版控的 `testWebGL.unity`。

### 使用 Driver 的資產

2026-12-30 以腳本 GUID 搜尋。下列材質資產都是沒有終點的循環，沿用 fps，不需要改接。材質 Driver 改為只收數值後，要核對它們的播放速度與順序不變。`SpriteFramePlayer` 的使用點在[已經改接](#已經改接)。

| 專案 | 使用點 |
|---|---|
| 蹦火 | `TextureSheetDriver`：`5x5 24fps.asset`、`Sulfuric Fire Line_TextureSheet.asset`、測試場景 `SpringBoneTest.unity`。`TextureSequenceDriver`：`低密度.asset`、`高密度.asset`、測試場景 `boat fishing test.unity`（2 處）。`TextureScrollDriver`：`原版水管噴流.asset`。`MaterialController`：`pip.prefab`、`Fishing Hose.prefab`、`Sulfuric Fire Line.prefab`、`Torch Performance.prefab` 與上述測試場景。Editor 工具 `FishingBoatPrefabSetup.Migration` 以字串設定 `MaterialController` 的 `driver`。 |
| 共用套件 | Unified-Solver 的測試場景 `test solver mesh.unity` |

KFC 原本的 `DOSpriteAnimation` 使用點與遷移條件在 [TweenBehaviour 遷移計畫 § Sprite 逐格播放遷移](TweenBehaviour-Migration-Plan.md#sprite-逐格播放遷移)，已全部改接（2026-12-31）。

### 改接的先後

KFC 的循環使用點依賴三件事：`Behaviours.Timer` 的進度事件、元件版 Repeater、保留零頭的接續。少了最後一項，每圈都會多出一點時間，循環會逐漸變慢。順序是三件事完成、KFC 改接、移除 `SpriteFramePlayer` 的時鐘、刪除 `DOSpriteAnimation`，2026-12-31 依序完成。

VCP 的兩項改接與內建重複的退役不等這些工作，已於 2026-12-31 完成。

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
| `RepeatCount: N` 或 `-1` | Timer 的 `RepeatCount` 改為 0。加上 Repeater，`count` 填原值。Prefab 與有限次數用[元件版](#元件版-repeater)；一直循環的場景物件也可用內嵌的 `RepeaterObject`。下列事件兩者相同。 |
| （新增） | Timer 的 `_Completed` 加一筆呼叫 Repeater 的 `Resolve()`；Repeater 的 `_resolving` 加一筆呼叫 Timer 的啟動方法（`Behaviours.Timer.Start()`，或自訂元件的對應方法）。 |
| `_Repeated` 上的呼叫 | 搬到 Repeater 的 `_resolving`，呼叫次數與原本相同。每輪結束都要做的事（含最後一輪）改放 Timer 的 `_Completed`。一直重複時兩者沒有差別。 |
| `_FinalRepetition` 上的呼叫 | 搬到 Repeater 的 `_resolved`。 |
| `_Completed` 上的呼叫（原意是整段結束才做） | 一直重複時原本就不會觸發，不動。有限次數搬到元件版 Repeater 的「全部播完」事件。 |

資料由 Unity 改寫：在 Inspector 手動改，或寫可重跑的 Editor 腳本（先列出變更、再套用），做法見 [Unity agent 操作](../.agents/skills/unity-agent-operations/SKILL.md)。不直接編輯場景文字檔：KFC `b8637af` 改接 A005 時把元件的文字插進另一個物件中間，場景結構損壞，到 2026-12-26 才發現並修復（KFC `a492abb`）。唯一的例外記在[改接時的場景存檔](#改接時的場景存檔)。

### 改接後不同的行為

| 項目 | 內建重複 | 單次 Timer 加 Repeater |
|---|---|---|
| 延遲（`Delay`） | 只在第一輪前等一次。 | 每一輪啟動前都會等。盤點到的重複 Timer 延遲都是 0。 |
| 最後一次重複的通知順序 | 先 `_FinalRepetition`，再 `_Repeated`。 | 先 `_resolving`（含再啟動），再 `_resolved`。 |
| 等待物件（`Waiting()`） | 一個 `Wait` 等到所有重複結束。 | 每輪是新的一輪，`Wait` 在該輪結束時結束。每次啟動後重新取得。 |
| `IsCompleted` | 所有重複結束才為 true。 | 每輪結束時為 true，再啟動後回到 false。 |
| 完成事件 | 整段結束觸發一次。 | 每輪結束都觸發。 |

### SO 版的限制

有限次數的重複若用 `RepeaterObject` 純場景接線，沒有「全部播完」的事件，重新啟用時也不會重置次數。這兩種需求改用[元件版 Repeater](#元件版-repeater)；元件版完成前以程式接線處理，如 KFC 的 `TentacleTrap` 在自己的 `OnEnable` 裡重置。

目前正式內容的重複都是一直循環，有限次數只出現在 MotionGen 的測試場景。

### 改接時的場景存檔

`vcp_AudioClient.unity` 很久沒有存過。2026-12-31 以 6000.6.0f1 改接後直接存檔，除了目標的 Timer 與新增的 `RepeaterObject`，另有 282 個物件被重新序列化，目前腳本已沒有的欄位資料會消失（清單見 [Requirements.Virtual-Chat-Partner](Requirements.Virtual-Chat-Partner.md#場景下次存檔時的影響)）。

為了不讓改接順帶丟資料，這個場景改用以下做法，由派工的主 session 在 2026-12-31 決定（「不手改 YAML」是它派工時訂的限制，它為這個場景開例外）：

1. 由 Editor 腳本改接並存檔，取得 Unity 產生的序列化內容。
2. 以腳本按整個 `--- !u!` 區塊把 Timer 與新增的 `RepeaterObject` 兩塊併回原檔，其餘位元組與換行格式不變；確認新區塊的 fileID 沒有重複、引用都指得到。
3. 以批次模式從合併後的檔案重新載入核對，不存檔。

沒有採用的做法是整個場景存檔。要改回整檔存檔，在編輯器開啟場景存一次即可，代價是上述欄位。

KFC 的改接比照同一做法（派工的主 session 同意同類情形沿用）：`Start.unity` 整檔存檔會另外重新序列化 23 個不相干的物件，`Loading.prefab` 3 個，提交裡只併回本次改接的區塊。

腳本寫入接線時，事件目標型別要寫具體型別（`Yu5h1Lib.RepeaterObject, Yu5h1Lib.Common`）。寫成泛型基底時，匯出工具回報 `StaleTargetType`。

核對結果：匯出工具的接線狀態統計與改接前相同，沒有遺失的引用；進入 Play Mode 後 15.00、30.05 秒各呼叫一次，停用 40 秒沒有呼叫，重新啟用後 15.00 秒呼叫。

## 決策理由與替代方案

- **Timer 不繼承 `Resolver<T>`。** 繼承後序列化事件名會變成 `resolved`，與 Timer 既有的 `completed` 語意衝突。Timer 是 Repeater 的使用者，兩者各自獨立。
- **次數的定義沿用舊值。** `Repeater.count` 接在「完成後再啟動」的位置時，就是可再啟動的次數，與 `RepeatCount` 相同，資料可以直接搬。[KFC 計時與 Tween 接線](Tween-Unity-Validation.md#kfc-計時與-tween-接線) 以 `count = 2` 驗證共跑三輪。
- **`SpriteFramePlayer` 不保留自己的時鐘。** 使用者決定拿掉（2026-12-31）。留著就會有 fps 與 Timer 兩個速度來源，循環也會有兩套做法。
- **進度 1 只由 `Behaviours.Timer` 送出。** 由 Core 補發的話，用程式接線的消費端也直接受惠，但會改變既有訂閱端的終點值（2026-12-31 使用者決定）。
- **播放次數與結束通知不加在 `SpriteFramePlayer` 上。** 使用者要把時間交給同一種元件控制，讓各元件各司其職（2026-12-30）。次數與循環歸 Repeater，結束歸 Timer；加在播放元件上，每種目標都得重做一次。
- **Driver 不直接引用 Timer。** 直接引用寫起來較短，但連續捲動、手動指定影格與補間都沒有 Timer 可引用，共用的 Driver 資產也無法保存單一實例的計時狀態。
- **秒數與 fps 不同時生效。** 兩者都能決定速度，同時使用會讓圖片與計時的結束時間對不上，因此 fps 只留給沒有終點的材質循環。
- **新增元件版，保留 SO 版。** 場景內嵌的 SO 不存進 Prefab，整組要做成 Prefab 就需要元件版。SO 版在場景內嵌與刻意全域共享的用途不變，已有場景在用。
- **`_resolving` 與 `_resolved` 在最後一次計次時都會觸發。** 這是 Resolver 的既定行為（2026-06-12 定案），重新開始靠 `Reset()`。
- **舊序列化資料用改接處理，不留相容欄位。** 盤點後仍帶重複設定的資料只有兩處（VCP、MotionGen 各一），逐一改接比在 Core 留一份隱藏欄位單純。
- **內建重複保留到消費端都改接並驗收才移除。** 退役前確認 C# 呼叫、Scene、Prefab、實例覆寫與 UnityEvent 都沒有殘留。

## 驗收

### 待改接

| 使用點 | 原有行為 | 改接後的驗收條件 |
|---|---|---|
| MotionGen `test.unity`（要保留時） | 每輪 1 秒共三輪。前兩輪結束各觸發一次 `_Repeated`，第二輪結束時先觸發 `_FinalRepetition`，第三輪結束觸發 `_Completed`。 | 共跑三輪後停止。`_resolving` 觸發兩次，`_resolved` 在第二次時觸發一次。 |

### 已通過

| 使用點 | 驗收結果 |
|---|---|
| KFC `A005.unity` 的 `TentacleTrap` | 2026-11-17：每滿 5 秒呼叫一次 `Cast()`，停用後停止，重新啟用後 Timer 與 Repeater 從頭開始。2026-12-31 退役後重跑：四次間隔都是 5.020 秒，停用後停止、重新啟用從頭開始（以完成事件與其接線核對，未另外核對掃描結果）。[驗證紀錄](file:///W:/UnityProject/KFC/Documentation/TentacleTrap-Validation.md) |
| VCP `sequential` 請求的思考提示 | 2026-11-17：每秒計次並保留原顯示條件，請求結束後停止，下一次請求從零開始。2026-12-31 退役後重跑：每秒一次、`Stop()` 後不多跳、下一次請求從一開始（以正式場景的請求物件推進計時，沒有連線伺服器）。[驗證紀錄](file:///W:/UnityProject/Virtual-Chat-Partner/Documentation/ThinkingTimer-Validation.md) |
| 三輪與事件順序、舊 `Wait` 的隔離 | 2026-11-17：[KFC 計時與 Tween 接線](Tween-Unity-Validation.md#kfc-計時與-tween-接線)。MotionGen 另以隔離驗證確認三輪、事件順序與舊 `Wait` 的隔離，原場景接線未改。2026-12-31 退役後以隔離測試重跑「Timer 加 Repeater 跑三輪」與舊 `Wait` 的隔離。 |
| VCP `vcp_AudioClient.unity` 的 `characterplatform` | 2026-12-31：每滿 15 秒呼叫一次，停用時不呼叫，重新啟用後從頭計時 15 秒。退役後重跑結果相同。語音事件本身的啟用／停用沒有實際播放語音核對。 |
| KFC `Loading.prefab` 的讀取圖示 | 2026-12-31：走 `UI_Manager.Loading` 的 `BeginLoad()`／`EndLoad()`，`Time.timeScale = 0` 下 `筆00` 至 `筆05` 依序循環、每格 0.167 秒，淡入淡出後停用，下一次顯示從 `筆00` 開始。連續 10 圈沒有累積偏移。第一次顯示時啟用當下的卡頓讓第一格停留約 0.6 秒。 |
| KFC 流星與 `繪製提示1_結果` | 2026-12-31：連續 10 圈影格順序與原公式相同。換格時間與原公式的差：流星最多 0.009 秒、提示最多 0.015 秒，第 2 圈起固定，沒有累積。停用再啟用從第一張開始，與原版相同。見下表。 |
| KFC `OldMan` | 2026-12-31：7 張依序循環，每張 1/7 秒。停用再啟用從第一張開始；原版是接著播。盤點沒有找到會停用它的接線，派工的主 session 接受這項差異。 |
| KFC 齒輪按鈕 | 2026-12-31：`A001`、`A002` 各兩個實例，逐一叫用原本的 UnityEvent，`SetSprite(0/1)` 顯示對應影格。沒有走實際的按鈕觸發流程。 |
| KFC `Simple.unity` 與 `KfcSpriteFrameSample` | 2026-12-31：改寫後的腳本全數通過。 |

流星與 `繪製提示1_結果` 第一圈的換格時間（秒，批次模式每步 0.005 秒）：

| 流星原公式 | 改接前 | 改接後 | 提示原公式 | 改接前 | 改接後 |
|---|---|---|---|---|---|
| 0.064 | 0.065 | 0.070 | 0.167 | 0.170 | 0.175 |
| 0.182 | 0.185 | 0.190 | 0.500 | 0.505 | 0.510 |
| 0.376 | 0.380 | 0.385 | 0.833 | 0.835 | 0.840 |
| 0.677 | 0.680 | 0.685 | 1.167 | 1.170 | 1.175 |
| 1.201 | 1.205 | 1.210 | 1.500 | 1.505 | 1.510 |
| 2.007（下一圈） | 2.010 | 2.015 | 1.833 | 1.835 | 1.840 |
| | | | 2.167 | 2.170 | 2.175 |
| | | | 2.500 | 2.505 | 2.510 |
| | | | 2.833 | 2.835 | 2.840 |
| | | | 3.000（下一圈） | 3.005 | 3.015 |

### 進度、元件版 Repeater 與 Driver

| 項目 | 通過條件 |
|---|---|
| 播一次 | 一組逐格圖片依序各顯示一次，最後一格有顯示，結束事件在其後觸發一次。單格時間比一次更新還短時，最後一格仍有顯示。 |
| 播 N 次 | `count` = 2 時共播三輪，「全部播完」在第三輪結束時觸發一次。`count` = 0 時首輪結束就觸發。 |
| 一直循環 | 持續播放，不觸發「全部播完」。 |
| 多個實例 | 同一個 Prefab 的兩個實例先後啟動，次數互不影響。 |
| 型別並存 | 6000.3.9f1 與 6000.6.0f1 的編輯器，以及執行檔，都能從 Prefab 正確讀回元件版 Repeater 的型別與 `count`。 |
| 重新啟用 | 播到一半停用再啟用，計時與次數都從頭開始。 |
| 接續的準確度 | 短輪長連續接續多輪，總時間與「輪長 × 輪數」的差距不隨輪數增加。 |
| 停頓後接續 | 停頓超過數輪再回來，只完成一輪並接續，不連續觸發完成事件，下一輪從不足一輪的零頭開始。 |
| `Stop(true)` | 兩種計時模式都在下一次 `Tick()` 完成並通知一次。`Stop(false)` 不通知。 |
| 單次消費端 | [受影響的使用點](#timer-要補的地方)行為與修正前相同。VCP 請求結束時思考提示不多跳一次。 |
| 既有材質資產 | [使用 Driver 的資產](#使用-driver-的資產)的播放速度與影格順序不變。 |

2026-12-31 的批次結果（兩個編輯器相同）：播一次、N 次、一直循環、多個實例、重新啟用、最後一格、`Stop(true/false)`、Prefab 讀回型別與 `count` 通過。0.07 秒的輪長接續 1000 輪，誤差維持在一次更新（0.02 秒）內；改用 `Start()` 時 100 輪就慢約 1 秒。停頓 0.55 秒只完成一輪。材質以測試用 Driver 資產確認換算式不變。

尚未驗證：執行檔、[使用 Driver 的資產](#使用-driver-的資產)的實際畫面。

### 退役

1. 重新盤點：各專案的程式沒有讀寫[退役時移除的部分](#退役時移除的部分)，序列化資料沒有非 0 的 `RepeatCount`，`_Repeated` 與 `_FinalRepetition` 沒有接線。
2. 移除後 Core 在 6000.3.9f1 與 6000.6.0f1 都能編譯並載入。
3. KFC、VCP、蹦火編譯通過。蹦火的三支 Editor 工具仍能找到 `_Completed` 與 `timer.Duration`，`_Completed` 上的 Prefab 覆寫仍在。
4. 已通過的使用點重跑一次，結果與上表相同。

2026-12-31 結果：四項通過。Core 在兩個編輯器重跑隔離測試；KFC、VCP、蹦火與 `Unity2DActionGame` 批次編譯通過。蹦火的三支 Editor 工具以欄位名比對核對（`_Completed`、`timer` 與 `Duration` 沒有改名），沒有實際執行工具。移除時鐘與刪除 `DOSpriteAnimation` 之後，同樣四個專案再次批次編譯通過。

## 尚未決定

無。
