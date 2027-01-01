# Camera Controller 共用服務與重構

> Task ID: camera-controller
>
> 共用控制工作：[Camera Controller 任務卡](http://127.0.0.1:8001/?scope=unity-extension&pin=camera-controller)。
>
> 狀態（2026-12-31）：〈重構步驟〉第 1 到 3 步做完。姿態入口與過渡（`10a3af2`）用於 Combat-Aesthetics 與 KFC，換鏡頭與返回（`076759e`）用於 KFC。MotionGen 與 VCP 還沒有遷移。

## 系統階層與關係

```text
UnityExtension 共用攝影機（Packages/common/Runtime/Camera）
├─ 輸入來源 ICameraInputSource：把裝置操作變成控制意圖 ─── 已有
├─ CameraController：持有狀態，唯一寫入攝影機的地方 ───── 已有
│  ├─ CameraFollow：跟隨 ──────────────────────────── 已有
│  ├─ CameraLookDirection：觀看方向，可鎖定 ────────── 已有
│  └─ 姿態入口：讓應用換成自己算的畫面 ───────────────── 已有
├─ CameraPose／CameraPoseBlend：一個畫面，與兩個畫面間的過渡 ─ 已有
└─ CameraShotPlayer：移到事件畫面、等待、通知、返回 ───── 已有

各應用（決定用哪個畫面）
├─ Combat-Aesthetics：第三人稱、第一人稱、事件鏡頭（CombatCameraDirector）
├─ KFC：2D 跟隨、多目標構圖、場景機位（KFC_CameraController）
├─ MotionGen：SceneView／第三人稱操作
├─ VCP：角色觀看、offset 編輯與保存
└─ Unity2DActionGame：側面跟隨（還沒接上）
```

**共用攝影機是一個殼**（使用者 2027-01-02 決定）。套件負責「怎麼控制、怎麼過渡、怎麼寫進攝影機」。有哪些鏡頭、什麼時候換、拍誰、玩家能不能跳過，由各應用自己做，說明也寫在各應用自己的文件裡。套件不分 2D 與 3D，也不提供鏡頭模式或切換的管理元件。

繼續發展自己的攝影機、不採用 Unity 官方的攝影機套件，是使用者 2026-12-30 的決定。

相關文件：3D 的模式與規則在 Combat-Aesthetics 的[鏡頭模式計畫](../../Combat-Aesthetics/Documentation/plans/Camera-Modes-Plan.md)；KFC 的盤點、問題與遷移步驟在 KFC 的[鏡頭盤點與重構計畫](file:///W:/UnityProject/KFC/Documentation/Camera-Analysis.md)。這裡只寫共用的部分。

## 目標

1. 應用可以用自己的算式決定畫面，同時仍只有一個地方寫攝影機。
2. 事件鏡頭可以移過去、停留、通知到位、再回來；中途換成別的鏡頭時畫面不跳。
3. KFC 接上之後，畫面和接上之前相同。
4. MotionGen 與 VCP 改用同一套控制，不再各自維護 Orbit。

## 已有的能力

| 能力 | 入口 | 現在誰用 |
| --- | --- | --- |
| 轉向 | `Orbit` | Combat-Aesthetics |
| 平移、遠近、視野、正交縮放 | `Pan`、`Dolly`、`AddFieldOfView`、`ZoomOrthographic` | 測試。`Pan` 另有震動元件呼叫，但沒有場景用它；`Dolly` 會用在 3D 計畫的滾輪 |
| 跟隨一個目標，可設偏移與平滑 | `SetTarget`、`follow` | Combat-Aesthetics |
| 固定觀看方向 | `look.locked` | 測試；2D 需要 |
| 把一個範圍框進畫面，透視與正交都支援 | `Frame(bounds, padding)`，只做一次，不持續追蹤 | 測試 |
| 立刻就位、重設 | `Snap`、`SetHome`、`ResetView` | Combat-Aesthetics 用 `SetHome`；其餘是測試 |
| 替換輸入來源、UI 有焦點時停用輸入 | `ICameraInputSource`、`inputEnabled` | Combat-Aesthetics |

EditMode 測試有 14 案：`CameraControllerTests` 10 案，`MouseKeyboardCameraInputTests` 4 案。這次只有閱讀，沒有執行。

其他套件裡已有、不要重做的：觸發區事件 `TriggerEvent2D`，視窗尺寸換算 `ViewportMath` 與 Core `CameraEx`，URP 攝影機堆疊 `CameraEx`。

## 鏡頭的結構

採用和 3D 計畫相同的四條規則。用 KFC 的 2D 鏡頭檢驗後，四條都成立，但有三條要補充：

| 規則 | 用 KFC 檢驗的結果 |
| --- | --- |
| 每種鏡頭只算出一個姿態，不寫攝影機 | 成立。補充：**姿態是算好的結果，不是「目標＋距離」**。KFC 縮放時距離與高度一起變，放不進「目標＋距離」的模型 |
| 一個地方決定用哪個姿態，只有它寫攝影機 | 成立，要分清楚兩件事：決定的是應用，寫入的是 `CameraController`。補充：**每台攝影機一個，不是整個遊戲一個**。KFC 同時有主攝影機、劇情與小地圖 |
| 震動是當格的位移，不改狀態 | 成立。現有的 `CombatMediumPresentationBridge` 是反例：它用 `Pan` 做震動，會改掉跟隨偏移而留下位移。KFC 沒有震動 |
| 玩家的觀看方向是獨立狀態，事件鏡頭期間不變 | 成立，但 KFC 不轉鏡頭。補充：2D 對應的狀態是**縮放比例**。它屬於平常鏡頭，不屬於事件鏡頭；KFC 演出中滾動滾輪，返回時才看得到 |

### 兩種過渡，結果不同

事件鏡頭返回時，目的地是還在跑的玩家。這時兩種算法的畫面不同：

| 算法 | 意思 | 誰用 |
| --- | --- | --- |
| 差值收到 0 | 目的地＋（起點與目的地最初的差），差值漸漸變 0。一開始就跟著目的地動 | 3D 計畫的 `CameraPoseBlend` |
| 固定起點 | 從起點往目前的目的地靠近。一開始幾乎不動，之後加速追上 | KFC 現在的做法 |

目的地不動時兩者相同。KFC 有三個區域鏡頭，都是玩家邊走邊離開時返回，所以會看出差別：玩家每秒移動 5 單位、返回 0.5 秒時，中途最多差約 0.6 單位。搬移不能改變畫面，因此兩種都要支援。

## KFC 要用到的能力

「需求還是做法」的判斷如下。逐項行為的完整清單在 KFC 文件的[每種行為歸誰](file:///W:/UnityProject/KFC/Documentation/Camera-Analysis.md#每種行為歸誰)。

| 能力 | 需求還是做法 | 反例檢驗 | 結論 |
| --- | --- | --- | --- |
| 應用交出姿態，由套件寫入 | 需求 | 3D 的第一人稱也不是「目標＋距離」 | 補；3D 計畫會做，KFC 直接用 |
| 換鏡頭與返回 | 需求 | 3D 事件鏡頭也要切入、停留、切回、中途取代 | 補；新增 `CameraShotPlayer` |
| 固定起點的過渡 | KFC 的做法，但屬於畫面相容的條件 | 3D 用另一種 | 補成換鏡頭的一個選項 |
| 移動不受時間暫停影響，等待會停住 | KFC 的做法 | 3D 的停留在暫停時應該停住 | 套件不讀時間；由呼叫者傳入 |
| 持續框住多個目標 | 需求，但算式是 KFC 的 | `Frame` 用對稱邊距，算出的距離不同 | 不補；KFC 算好後交出姿態 |
| 跟隨 | 需求，套件已有 | KFC 用 `SmoothDamp`，套件用指數平滑，軌跡不同 | 不改套件；KFC 用自己的算式 |
| 在場景擺機位的元件 | 需求 | 只有 KFC 使用；3D 的事件鏡頭由程式算出位置 | 不補。第二個專案要在場景裡擺機位時再搬 |
| 可不可以跳過、返回後通知全場 | KFC 的做法 | 3D 是被打中才提早結束 | 不補 |

### 不補的能力

KFC 沒有使用者，所以不列入：鏡頭震動、限制在關卡邊界內、多個鏡頭的優先順序、軌道運鏡。Unity2DActionGame 已決定改用共用鏡頭（2027-01-01），它也沒有用到這四項；它需要的是下面兩個設定。

正交大小目前也沒有使用者：KFC 是透視攝影機。3D 計畫已經把它放進姿態，之後真正的正交 2D 可以直接用，這裡不再加功能。

### 時間與更新時機

還沒實作。`CameraController` 補兩個設定，預設值等於現在的行為，已接上的應用不受影響：

| 設定 | 預設 | 用途 |
| --- | --- | --- |
| 用誰的時間（Core 的 `Timer.ISource`） | 世界時間 | 世界變慢、角色維持原速時，鏡頭指定角色的 `LocalClock` 才跟得上 |
| 什麼時候更新：每個畫面，或每個物理步 | 每個畫面 | 角色在物理步移動且沒有插值時，鏡頭跟著同一步，角色相對畫面才不抖 |

## 公開入口（暫定）

### 由 3D 計畫建立

`CameraPose`、`CameraPoseBlend`，以及 `CameraController` 的 `poseOverride` 與 `drawnPose`，定義以[3D 計畫的〈共用攝影機〉](../../Combat-Aesthetics/Documentation/plans/Camera-Modes-Plan.md#1-共用攝影機uruntimecamera)為準，這裡不重複。

### 由本文件建立：換鏡頭與返回

放在 `Packages/common/Runtime/Camera/CameraShotPlayer.cs`，namespace `Yu5h1Lib.CameraControl`。它是一般類別，不是元件，也不是單例；不認識 `Camera`、不讀裝置與時間，所以可以用 EditMode 測試。

```csharp
public enum CameraShotStart { Offset, Fixed }

public struct CameraShotTiming
{
    public float delay;
    public float duration;
    public CameraShotStart start;
    public Func<float, float> ease;
}

public delegate CameraPose CameraShotMix(CameraPose start, CameraPose drawn, CameraPose target, float progress);

public sealed class CameraShotPlayer
{
    public bool isActive { get; }
    public bool isTransitioning { get; }

    public void Play(Func<CameraPose> target, CameraShotTiming timing, Action arrived = null, CameraShotMix mix = null);
    public void Return(CameraShotTiming timing, Action returned = null, CameraShotMix mix = null);
    public void Cancel();

    public CameraPose Evaluate(CameraPose basePose, CameraPose drawnPose, float delayDelta, float moveDelta);
}
```

| 成員 | 行為 |
| --- | --- |
| `Play` | 從上次畫出的畫面移到 `target`。已在播別的鏡頭時直接取代，**最後呼叫的贏**；被取代的不通知。`target` 每次更新都重新詢問，所以可以追蹤移動的目標 |
| 到位之後 | 停在到位的那個畫面，不再追蹤，直到 `Return` 或下一次 `Play`。這是 KFC 現在的行為 |
| `Return` | 移回 `basePose`，也就是應用平常的鏡頭。完成後 `isActive` 變為否 |
| `Cancel` | 立刻回到 `basePose`，不通知 |
| `Evaluate` | 由應用在 `poseOverride` 裡呼叫。沒有鏡頭在播時傳回 `basePose`。時間為 0 時不推進，重複呼叫結果相同 |
| `delayDelta`、`moveDelta` | 等待與移動各用哪一種時間由呼叫者決定。KFC 的等待用一般時間，移動用不受暫停影響的時間 |
| `start` | 兩種過渡，見上一節。`Offset` 使用 `CameraPoseBlend` |
| `ease` | 沒有設定時等速 |
| `mix` | 應用自己的混合方式。KFC 的老人對話用它保留現在的移動方式，不把那個算法放進套件 |
| 通知的時機 | 狀態先更新完才通知。所以在 `arrived` 裡接著播下一個鏡頭是安全的 |

「是否可以跳過」不在這裡：KFC 在呼叫 `Return` 之前自己判斷。

3D 計畫**不必**等這個類別，它的 `CombatCameraDirector` 可以照原計畫自己處理切換。要不要改用由該應用決定，套件不要求。

### KFC 怎麼接

```csharp
void Awake()
{
    shared.poseOverride = (_, elapsed) =>
        shots.Evaluate(FollowPose(), shared.drawnPose, pendingDelayTime, pendingMoveTime);
}

void FixedUpdate()
{
    StepFollow(Time.fixedDeltaTime);
    shared.Evaluate(0f);
}
```

以上只示意關係。`pendingDelayTime`、`pendingMoveTime` 在 `Update` 累加，交給 `Evaluate` 後歸零，所以物理步的 `Evaluate(0)` 不會推進演出。**不能用 `elapsed` 代替**：遊戲暫停時 `elapsed` 是 0，演出會跟著停住，和現在不同。

遷移步驟、逐格比對與相容條件在 KFC 文件的[重構步驟](file:///W:/UnityProject/KFC/Documentation/Camera-Analysis.md#重構步驟)。

## 3D 計畫必須留好的地方

對照的是 2026-12-30 的鏡頭模式計畫。

| 需要的條件 | 為什麼 | 目前的計畫 |
| --- | --- | --- |
| 姿態同時帶視野與正交大小 | 之後加欄位會影響所有建立姿態的程式 | 已寫入 |
| 有 `poseOverride` 時，視野、正交大小與近裁切面用自己的狀態 | 否則 KFC 直接寫攝影機的值會和套件互相覆蓋 | 已寫入 |
| 過渡只處理位置與旋轉，不讀觀看方向或距離 | 2D 的旋轉固定不變 | 已寫入 |
| 第一人稱、滾輪換視角、事件規則不進套件 | KFC 不需要這些 | 已寫入 |
| 傳回的姿態**原樣寫入**，沒有跟隨目標時也會寫 | KFC 不使用套件的跟隨與距離 | 要寫清楚 |
| `Evaluate(0)` 可以在一幀內重複呼叫，會呼叫 `poseOverride`、更新 `drawnPose`，但不推進過渡與平滑 | KFC 在物理步計算跟隨，算完要立刻寫入；滑鼠畫線在同一幀讀攝影機位置 | 要寫清楚，並加一案測試 |
| `CameraPoseBlend` 由決定者呼叫，不要固定裝在 `CameraController` 裡 | KFC 返回時用另一種過渡 | 符合，實作時維持 |
| 經過時間由呼叫者傳入，過渡不自己讀 `Time` | KFC 的演出在暫停時照常移動 | `Apply` 已傳入時間；維持 |
| `poseOverride` 屬於每個元件，不做成靜態或單例 | 同一畫面有多台攝影機 | 符合，實作時維持 |
| 之後加震動時，位移加在 `poseOverride` 之後，而且**不算進 `drawnPose`** | KFC 的跟隨與所有過渡都以 `drawnPose` 為起點；把震動算進去，震完會留下偏移 | 還沒做；加的時候要遵守 |

## 重構步驟

| 步驟 | 做什麼 | 檔案 | 怎麼確認 | 風險 |
| --- | --- | --- | --- | --- |
| 1 | 姿態、過渡、`poseOverride` | 依 3D 計畫 | 該計畫的測試，加上「一幀內重複 `Evaluate(0)`」 | 現有第三人稱的畫面不能變 |
| 2 | `CameraShotPlayer` | 新檔與 `CameraShotPlayerTests` | EditMode：兩種過渡、目標移動、中途取代、在通知裡接著播、到位後停住、等待與移動使用不同時間、時間為 0 | 低；目前由 KFC 使用 |
| 3 | KFC 接上 | 只改 KFC，見 KFC 文件步驟 3、4 | 逐格比對 | 在 KFC 那邊 |
| 4 | 收斂 Orbit，遷移 MotionGen 與 VCP | 見下節 | 各專案的操作逐項比對 | 各自的保存與事件不能斷 |
| 5 | 移除 Core 的 `CameraController` | Core | 先確認各專案沒有繼承或呼叫 | Core 變更另外授權 |

步驟 4 和 KFC 無關，可以各自進行。

## MotionGen、VCP 與 Core

| 來源 | 既有能力 | 要保留的需求 |
| --- | --- | --- |
| MotionGen `Assets/Scripts/CameraSystem/CameraController.cs` 與其行為類別 | 模式切換、ICameraInput、SceneView、第三人稱 | 平移、旋轉、距離／FOV 調整與重設；把滑鼠按鍵、修飾鍵及 UI 判斷移出行為層 |
| VCP `Assets/Scripts/Control/TouchController.cs` | Orbit、拖曳、雙指縮放與 offset 編輯 | 角色 offset 保存、OffsetChanged、DistanceNormal、depthChanged、DragEnd 與重設的既有使用者 |
| [Core CameraController](../../Core/Runtime/Source/Control/CameraController.cs) | LookAt3rdPerson 的角度限制與 pivot 幾何計算 | 重用後刪除；Core 變更依既有授權規則處理 |

- Orbit 的幾何只留一份。SceneView 與 Orbit 共用可以重用的部分。
- 裝置輸入由各應用轉成操作意圖，讀取經由 `InputHandler`；契約不綁滑鼠按鍵或修飾鍵名稱。
- 停止操作不等於停止跟隨。
- 角色選擇、offset 保存、UI 焦點與游標鎖定由各應用負責。

## 既有卡片的建議

只是建議，還沒有改任何 `report.json`。

| 卡片與項目 | 狀況 | 建議 |
| --- | --- | --- |
| UnityExtension `camera-controller` 的摘要 | 寫「本輪僅」建卡，實作其實已完成一部分 | 改寫摘要 |
| 同卡：控制方法、輸入來源、跟隨、觀看方向 | 程式與測試都在，仍標進行中 | 跑過測試後標完成 |
| 同卡：2D 組合 | 以正交縮放為主，KFC 實際是透視攝影機 | 縮小為「固定方向＋跟隨可以組合」後完成；KFC 部分改由下面的新項目負責 |
| 同卡：Combat-Aesthetics 消費端 | 混合三件事：WhiteRoom 已接上；2D 已搬到 KFC；避障已由使用者在 2026-11-03 要求關閉 | 結案，避免再有人去做避障 |
| 同卡：VCP | 等待的多指觸控已完成 | 可以開始 |
| 同卡：三個專案的驗收 | 名單是舊的 | 改為 MotionGen、VCP、KFC |
| 同卡：缺少的項目 | | 新增「姿態與過渡」（隨 3D 計畫完成）、「換鏡頭與返回」 |
| Combat-Aesthetics `camera-controller-extraction` 全部六項 | 游標、特效、遮罩、淡出的程式 2026-11-03 起在 KFC，這個專案已沒有東西可拆 | 移到 KFC，對應 KFC 文件步驟 1a、1b；本卡結案 |
| Combat-Aesthetics `refactor-plan` 的攝影機項目 | 只是前兩張卡的總覽 | 結案；`Refactor-Plan.md` 的同名章節改成一行連結 |
| Combat-Aesthetics `kfc-migration-support`：舊入口委派、相機控制與輔助 | 程式已在 KFC | 相機項目結案；舊入口委派刪去攝影機的部分，其餘另外確認 |
| 沒有卡片：`CombatMediumPresentationBridge` 的震動會留下偏移 | 3D 計畫已記錄；目前沒有場景使用 | 啟用之前先修，不急著開卡 |

KFC 自己的卡片寫在 KFC 文件的[既有卡片要改的地方](file:///W:/UnityProject/KFC/Documentation/Camera-Analysis.md#既有卡片要改的地方)。

## 尚未決定

共用套件這一側沒有需要使用者決定的題目。KFC 有兩題，寫在 KFC 文件的[尚未決定](file:///W:/UnityProject/KFC/Documentation/Camera-Analysis.md#尚未決定)。
