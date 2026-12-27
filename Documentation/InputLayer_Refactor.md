# InputLayer 重構計畫

> Task ID: input-layer-refactor

> 目標：三套輸入後端（Legacy / InputSystem / WebGL JS Bridge）統一在 `InputHandler.IBackend` 抽象，
> 上層 component 不感知底層差異。
> 狀態：✅ **已完成（2026-06-08 核對屬實）**。詳見底部「施工結果」。唯一未做＝ WebInputBackend（本輪刻意 YAGNI）。
> 實際落地：package id 已改 `com.yu5h1.inputsystem`；`InputSystemBackend` 在 `InputSystem/Runtime/Backend/`；
> common 端三檔在 `common/Runtime/Input/`（命名與草案略異：`LegacyInputBackend`、`KeyCodeEvent`，namespace `Yu5h1Lib.Input`）；`InputHelper.cs` 已整檔刪除。

---

```text
UnityExtension
└─ 上層元件 → InputHandler.IBackend
   ├─ common → LegacyInputBackend
   └─ InputSystem → InputSystemBackend
```

實作入口為 [InputHandler](../Packages/common/Runtime/Input/InputHandler.cs)、
[LegacyInputBackend](../Packages/common/Runtime/Input/LegacyInputBackend.cs) 與
[InputSystemBackend](../Packages/InputSystem/Runtime/Backend/InputSystemBackend.cs)。
下方草案及檔案清單沿用規劃時的名稱。

## 已定案（討論結果）

### 套件命名
- `Packages/Input` → `Packages/InputSystem` ✅（使用者已改）
- displayName `Yu5h1Lib.InputSystem`，package id `com.yu5h1.inputsystem`（待改 package.json，目前仍 `com.yu5h1.input`）

### 抽象層
- 引入 `InputHandler.IBackend` 巢狀介面（介面活在唯一消費者旁）
- `InputHandler.CurrentBackend` static property，預設 `LegacyBackend`
- 砍掉現有 `Func<>` 個別欄位（破壞性，無外部依賴）
- 各 package 在 `[RuntimeInitializeOnLoadMethod]` 設 `CurrentBackend`
- **多 backend 並存策略**：偏好「編譯時互斥」(`#if UNITY_WEBGL` → Web；`#elif ENABLE_INPUT_SYSTEM` → IS；`#else` → Legacy)

### Component 設計
- `KeyCodeEventHandler` 重構為 `InputKeyEvent`（命名與 `InputActionEvent` 對齊）
- `KeyCodeEventHandler` 標 `[Obsolete("Use InputKeyEvent")]`
- **不**讓 `InputKeyEvent` 與 `InputActionEvent` 共用基底類別（驅動模型差太多：poll vs event-driven、KeyState vs InputAction phase）
- `KeyCodeEventManager` singleton 廢除：注入 backend 用 `[RuntimeInitializeOnLoadMethod]`、handler 自己 `Update()`

### `InputKeyEvent` 欄位定案
```csharp
public KeyCode mainKey;
public KeyState state;             // Down / Hold / Up（mainKey 評估）
public KeyCode[] whileHolding;     // AND 前置條件，全部須當前按住（不分 Down/Up）
public UnityEvent Event;
```

觸發條件：`Evaluate(mainKey, state) && whileHolding.All(GetKey)`

**砍掉舊 `extras` 的 OR-alternatives 語意**（無實際需求；OR 用兩個 component 即可）。

⚠️ Doc 註記：
- Up 狀態 + whileHolding：若 prerequisite 比 mainKey 先放開，**不會**觸發（依使用者期望的「當前狀態」語意）
- Toggle 鍵（CapsLock/NumLock）：`GetKey` 回傳「物理按住中」非「toggle 狀態」
- Hold 狀態：每幀觸發，prerequisite 中途放開會斷段

**未來可能加的 Any 模式**：先不做（YAGNI），需要時再開新欄位 `KeyCode[] alternatives` 或 `TriggerMode` enum。

### InputHelper：整檔刪除
原 `InputSystem/Runtime/Utility/InputHelper.cs` 是早期隨意應用，不是合格的 backend，**整檔刪除**。內容三類處置：

| 類別 | 內容 | 處置 |
|------|------|------|
| A. Primitives | `GetKeyDown(Key/KeyCode)` / `GetMouseButton*` / `MousePosition` / `GetButton*(string)` / `GetAxis(string)` / `GetTouch(int)` | method body 搬進 `InputSystemBackend : IBackend` |
| B. Action 捷徑 | `Submit` / `Cancel` / `Navigate` / `Direction` / `GetNavigate` | 直接刪除 |
| C. 語法糖 | `Tab/Escape/Enter/Space`、`ShiftHeld/CtrlHeld/AltHeld`、`Up/Down/Left/Right`（WASD）、`MouseLeftDown` 等具名 accessor、所有 `Gamepad*` 屬性、`ClearInput/EnableInput/DisableInput`、`GetCurrentDeviceType` | 直接刪除 |

`InputSystemCompat` 處理：
- 保留 `KeyCode → Key` cache（`InputSystemBackend` 內部使用）
- 移除現有的 `[RuntimeInitializeOnLoadMethod]`（搬到 `InputSystemBackend` 自己註冊）
- 可選：把 cache 邏輯併入 `InputSystemBackend.cs`，整檔砍掉

### WebInputBackend：本輪不實作
- 留現有 `WebInput` 不動
- 將來實作時，**backend 自己維護 `prevPressed` set**（不擴充 `WebInput` API），對 `IsKeyPressed` 做 frame-to-frame diff 推導 Down/Up

---

## Open Questions

### ~~Q1：`InputKeyEvent` 的 key 欄位型別~~ ✅ 定案
- 用 `KeyCode`。modifier/chord 需求由 `whileHolding` 欄位涵蓋（見上）。

### ~~Q2：WebInputBackend 的 Down/Up edge detection~~ ✅ 定案
- 本輪不實作。將來由 backend 自己維護 `prevPressed` set 推導。

### Q3：Backend 多並存的 testing 場景（本輪不做）
- `CurrentBackend` 是 global mutable static → test 切換需 teardown 還原
- 將來可加 `using var scope = InputHandler.OverrideBackend(mock)` (IDisposable)

### ~~Q4：InputHelper 命名/位置~~ ✅ 定案
- 整檔刪除。Primitives 搬 backend，捷徑與語法糖全砍。

---

## IBackend 草案（暫定 API）

```csharp
namespace Yu5h1Lib
{
    public static class InputHandler
    {
        public interface IBackend
        {
            bool GetKeyDown(KeyCode k);
            bool GetKey(KeyCode k);
            bool GetKeyUp(KeyCode k);
            bool GetMouseButtonDown(int b);
            bool GetMouseButton(int b);
            bool GetMouseButtonUp(int b);
            Vector2 MousePosition { get; }
            float GetAxis(string name);
            float GetAxisRaw(string name);
            bool GetButtonDown(string name);
            bool GetButton(string name);
            bool GetButtonUp(string name);
            Touch GetTouch(int index);
        }

        public static IBackend CurrentBackend { get; set; } = new LegacyBackend();

        public static bool GetKeyDown(KeyCode k) => CurrentBackend.GetKeyDown(k);
        // ... 其他 13 個方法委派
    }
}
```

---

## 施工結果 ✅

1. ✅ `IBackend` interface + `LegacyBackend`（common）
2. ✅ `InputHandler` 重寫為 `CurrentBackend` 委派型 facade，舊 `Func<>` 欄位全砍
3. ✅ `InputSystemBackend : IBackend`（InputSystem package，`#if ENABLE_INPUT_SYSTEM`）
4. ✅ `InputHelper.cs` 整檔刪除；`InputSystemCompat` 移除 `RuntimeInitializeOnLoadMethod`
5. ✅ `InputKeyEvent`（common）— `key` / `phase` / `whileHolding` / `_Event`，`[FormerlySerializedAs]` 向後相容
6. ⏳ `WebInputBackend`（WebSupport package）— 本輪不做
7. ✅ `KeyCodeEventHandler` / `KeyCodeEventManager` 整合進 `InputKeyEvent`，舊檔刪除

---

## 受影響的檔案路徑（原草案，相對於 Packages）

```
common/Runtime/Input/
  InputHandler.cs                ← 重構成 IBackend facade
  KeyCodeEventHandler.cs         ← [Obsolete]、保留向後相容
  KeyCodeEventManager.cs         ← 廢除
  (NEW) IBackend 巢狀於 InputHandler
  (NEW) LegacyBackend.cs
  (NEW) InputKeyEvent.cs

InputSystem/Runtime/
  Component/InputActionEvent.cs  ← 不變
  Utility/InputHelper.cs         ← 拆分（原語移除、語意保留）
  Utility/InputSystemCompat.cs   ← 留 KeyCode→Key cache，刪 RuntimeInitialize 註冊（移到 backend）
  (NEW) Backend/InputSystemBackend.cs

common/Runtime/WebSupport/Scripts/
  WebInput.cs                    ← 加 WasPressedThisFrame / WasReleasedThisFrame
  (NEW) WebInputBackend.cs
```
