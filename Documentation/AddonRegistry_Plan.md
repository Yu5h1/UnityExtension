# AddonRegistry — Component→Addon 自動映射

> Task ID: addon-registry

```text
UnityExtension
└─ AddonRegistry
   ├─ Resolver 判定元件與附加元件的對應
   └─ Editor 選單依對應結果補齊附加元件
```

## 實作紀錄

> 原規劃版（IBindable 過濾 + 固定 InitializeOnLoadMethod 建表）**已被實作取代**。實際架構演化成可插拔 resolver。下方為現況真相。

### 實際檔案位置

| 檔案 | 路徑 |
|------|------|
| `AddonRegistry` | [`Packages/common/Editor/Utility/AddonRegistry.cs`](../Packages/common/Editor/Utility/AddonRegistry.cs)（**非** Editor/Core） |
| `AddonForAttribute` | [`Packages/common/Runtime/Attribute/AddonForAttribute.cs`](../Packages/common/Runtime/Attribute/AddonForAttribute.cs) |

### 與原計畫的關鍵差異

| 項目 | 原計畫 | 實際實作 |
|------|--------|---------|
| 過濾條件 | 掃 `IBindable` MonoBehaviour | **無 IBindable**（已刪）。只篩 `MonoBehaviour` 子類，target 由 resolver 決定 |
| 建表時機 | `[InitializeOnLoadMethod]` eager | **lazy + `_dirty` flag**，首次存取 `Map` 或註冊新 resolver 才 `Build()`，避開 init 順序問題 |
| 映射來源 | RequireComponent + AddonFor 兩條寫死 | 抽成 `IAddonResolver` 策略，可 `RegisterResolver()` 外掛（如 bootstrap 註冊 `OpsGenericResolver`） |
| 查詢 | exact-match | `TryGetAddonType` **沿繼承鏈往上找**最接近匹配 |
| 預設 resolver | 兩條都開 | 預設**只開 `AddonForResolver`**；`RequireComponentResolver` 寫好但註解掉（`AddonRegistry.cs:31`，因 RequireComponent 常是結構依賴非映射意圖） |

### 內建 resolver

- **`AddonForResolver`**（預設啟用）：讀 `[AddonFor(typeof(X))]`（`AllowMultiple`），1:N
- **`RequireComponentResolver`**（預設關閉）：讀 `[RequireComponent]` 的 m_Type0/1/2，排除 `Transform`/`RectTransform`/`CanvasRenderer`（避免誤判）

### 對外 API / Menu

- `TryGetAddonType(Type, out Type)` / `AddMissingAddons(GameObject)` / `AddMissingAddons(GameObject[])`（批次 Undo group）
- `RegisterResolver(IAddonResolver)`
- Menu：`CONTEXT/Component/Add Addon`、`GameObject/Addons/Print_Map`、`/Rebuild`、`/Add Missing`（對 Selection 批次）
