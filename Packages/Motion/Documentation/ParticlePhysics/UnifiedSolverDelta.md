# Unified-Solver 在復刻完成後的變動

> 用途：Motion package 的粒子物理在 2026-11-14～16 復刻了 Unified-Solver 套件的擴充功能。舊套件之後為 BonghuoVR 繼續新增與修正功能；依舊套件 [handoff 的 Direction](../../../Unified-Solver/handoff.md#direction-2026-11-14-user-decision)，這些變動在 BonghuoVR 切換前也要在 Motion package 復刻。本文件逐項列出這些變動、Motion package 目前有沒有對應，以及是否需要復刻。
>
> 比對範圍（UnityExtension repo，路徑 `Packages/Unified-Solver`）：
>
> - 起：`df43678`（2026-11-16），第 4 階段交付當天的第一個提交。
> - 訖：`8396198`（2026-12-17）。到 UnityExtension `94cbce3`（2026-12-26）為止，這個路徑沒有更新的提交。
> - Motion package 以同一個 `94cbce3` 的內容比對；`Runtime/Particles`、`Editor/Particles` 與本資料夾最後一次變動是 `67a02fe`（2026-11-16）。
>
> 每一項的「Motion 現況」都讀過程式確認（含 `.compute`、`.hlsl`、`.shader`），不只靠關鍵字搜尋。
>
> 與其他文件的關係：遷移方向、階段、舊套件的依賴清單與新舊數值對照在 Motion repo 的 [GPU 物理自有化計畫](../../../../../../Motion/Documentation/GpuPhysicsMigrationPlan.md)，本文件不重複。繪製規則在 [ParticleRendering](ParticleRendering.md)，世界與配置規則在 [ParticleWorld](ParticleWorld.md)，數值求解在 [ParticleSolver](ParticleSolver.md)，擴充行為在 [ParticleExtensions](ParticleExtensions.md)。舊套件的變動說明在它的 [CHANGELOG](../../../Unified-Solver/CHANGELOG.md)。

## 總覽

| 項目 | 提交 | Motion 現況 | 是否需要復刻 |
|---|---|---|---|
| [1. 魚身改用 URP 光照](#1-魚身改用-urp-光照) | `1770377`、`21021c8` | 已復刻（2026-12-27，`47c01f6`） | 已完成（EditMode 204/204 通過） |
| [2. 依 URP rendering layers 過濾光照](#2-依-urp-rendering-layers-過濾光照) | `9171c5c` | 已復刻（2026-12-27，涵蓋魚身與剛體碎片，`47c01f6`） | 已完成（EditMode 204/204 通過） |
| [3. 模擬原點](#3-模擬原點) | `133c4a7`、`8396198` | 已實作於 `ParticleWorld`（2026-12-27，`47c01f6`） | 已完成（EditMode 204/204 通過） |
| [4. Play 中編輯材質立即生效](#4-play-中編輯材質立即生效) | `d46d744`、`7bdab0a` | 已有，做法不同（已補上更換 shader 重建並驗證） | 不需要 |
| [5. 重用驅動器的三項修正](#5-重用驅動器的三項修正) | `df43678`、`1307b83`、`8b23eaa` | 沒有這個機制 | 不需要 |
| [6. 以組件名稱引用第三方求解器](#6-以組件名稱引用第三方求解器) | `3cfd209` | 不引用第三方求解器 | 不需要 |
| [7. Unity 6000.6 的相容修正](#7-unity-60006-的相容修正) | `08e59ad`、`daa797f` | 沒有用到出問題的 API | 不需要 |

## 需要復刻

### 1. 魚身改用 URP 光照

- **提交**：`1770377`（2026-11-26）、`21021c8`（2026-11-28）。
- **改了什麼**：舊套件的魚身 shader（`SolverArticulatedMesh.shader`）從固定光線方向改寫成 URP 的光照：
  - 主光的漫射與高光，逐頂點的環境光，一次環境反射取樣，霧。
  - 法線貼圖（切線跟著身體的座標框一起變形）、金屬度與平滑度貼圖、透明裁切、剔除模式。
  - 點光與聚光逐像素相加，不含陰影；Forward 與 Forward+ 都支援。
  - 新屬性 Shade Strength：1 是一般漫射，0.5 是半漫射，0 是每一面受光相同；高光不受影響。預設 1，既有材質外觀不變。
  - 陰影 pass 改用 URP 的陰影偏移。
  - 繪製元件（`SolverMeshRenderer`）建立執行用材質時，從來源材質複製所有同名屬性，並依屬性內容開關四個 keyword（法線貼圖、金屬貼圖、透明裁切、關閉環境反射）。
- **為什麼改**：提交訊息記錄兩個原因。GPU 魚要和粒子系統畫的魚用同一種材質外觀；夜間由火光照亮的魚群，原本比 URP Particles/Lit 的魚暗很多。
- **Motion 現況**：沒有。`Runtime/Particles/Rendering/Shaders/ParticleArticulatedMesh.shader` 仍是固定光線方向 (0.5, 1, 0.3) 加 0.3 + 0.7 × N·L，只有底色貼圖與顏色，沒有切線、法線貼圖、高光、額外光源與霧。這是 [ParticleRendering 的關節網格（REND-05）](ParticleRendering.md#關節網格rend-05) 當時照原 shader 規定的結果；該規格的〈目標〉把「改用 URP 光照」列為不在目標內。
- **是否需要復刻**：需要。ParticleRendering 的目標是外觀與舊套件相同、BonghuoVR 切換時不必重做美術；舊套件改寫後，這個條件對魚身已不成立。
- **復刻時要一併處理**：
  - ParticleRendering 的 REND-05 與〈目標〉的不在目標項要改寫，這是規格變更。
  - Motion 的四個繪製 shader 都支援 VR 單通道立體繪製（[REND-02](ParticleRendering.md#單通道立體繪製rend-02)）；舊套件改寫後的魚身 shader 仍沒有立體實例化的宣告。復刻時這項支援要保留，不能照抄而退步。
  - Motion 的繪製元件直接複製外觀指定的材質（`PhysicsParticleRenderer.PrepareMaterial`），來源材質本身就使用 Motion 的 shader，所以不需要舊套件那種跨 shader 的屬性名稱對應。keyword 由誰設定（材質檢視器或繪製元件）在設計時決定。
  - 套件依賴見〈待使用者決定〉第 1 題。

### 2. 依 URP rendering layers 過濾光照

- **提交**：`9171c5c`（2026-12-02）。
- **改了什麼**：舊套件的繪製設定（`SolverRenderProfile`）新增 rendering layer 遮罩，預設是 Default 層。URP 開啟 Light Layers 時，光源的 rendering layers 與身體沒有共同位元就不照亮它。
  - 魚身：遮罩以材質屬性傳給 shader，主光與額外光源都依它過濾。原因是魚身的繪製呼叫不能指定 rendering layer。
  - 剛體與凸包：遮罩放進繪製參數，由它們自己的材質判斷。
  - 環境光、反射與陰影投射不過濾。
- **為什麼改**：未記錄。提交訊息只說明做法與預設值。
- **Motion 現況**：沒有。外觀 profile（`PhysicsParticleAppearance` 與其子類別）沒有這個欄位；繪製元件的四種外觀都走同一個不能指定 rendering layer 的繪製呼叫（`PhysicsParticleRenderer.cs` 第 272 行），shader 也都是固定光線方向，沒有可過濾的光源。
- **是否需要復刻**：需要，而且要等第 1 項：有了真正的光源才有東西可過濾。
- **復刻時要一併處理**：Motion 的剛體碎片也走不能指定 rendering layer 的繪製呼叫，所以碎片同樣要把遮罩當成材質屬性傳入，做法會和舊套件的剛體路徑不同。

## 需要處理，做法尚未決定

### 3. 模擬原點

- **提交**：`133c4a7`、`8396198`（都是 2026-12-17）。
- **改了什麼**：BonghuoVR 使用的第三方求解器新增了模擬原點：粒子位置改存「相對於原點」的值，原點移動時會發出通知。舊套件新增 `SolverSpace`，以反射找出原點與通知，並在每個直接讀寫粒子位置的地方換算：
  - 寫入：錨定目標、重用時寫回的靜止位置、抓取的手部位置、依 layer 碰撞的方塊中心、魚的生成點、volume 中心、生成範圍中心、游動目標。
  - 繪製：網子與魚身的 shader 在讀出位置後加回原點。
  - 原點移動時，睡眠中身體記下的姿勢跟著平移，避免睡眠者被喚醒或被拉走。
  - 求解器沒有模擬原點時，所有換算都是加減零。
- **為什麼改**：提交訊息記錄的原因是 32 位元浮點數的世界座標在離原點約 850 m 處精度不足，鬆開的網子側向凍住（BonghuoVR 記為 R15）。
- **Motion 現況**：沒有。Motion 的求解器把粒子位置存成 32 位元的世界座標（`Shaders/ParticleWorldData.hlsl` 的 `_Position`），`Runtime/Particles` 的程式、三個 compute shader 與所有 shader 都沒有原點或平移的概念。[ParticleSolver〈單位與座標〉](ParticleSolver.md#單位與座標) 已寫明這個限制，並建議遠離原點的場景把世界座標原點移近模擬區域。
- **是否需要復刻**：需要處理。BonghuoVR 的網子就在離原點約 850 m 的地方，切換到 Motion 後會遇到同一個精度問題。做法有兩種，見〈待使用者決定〉第 2 題，本文件不預設答案。
- **未記錄**：
  - 原點何時移動、由誰決定，屬於 BonghuoVR 內嵌的求解器（`Packages/com.bonghuovr.unified-solver`）。撰寫本文件的機器上，BonghuoVR 的 checkout 沒有這個內嵌套件，文件裡也找不到 R15，所以這部分沒有讀到程式。
  - 若 Motion 要有自己的模擬原點，下列位置目前都直接使用世界座標，需要逐一檢查：發射器的生成點（`ParticleEmitter`）、生成範圍中心（`ParticleBodyRunner`）、volume 中心（`ParticleVolume`）、游動目標、錨定與抓取的目標、碰撞體的姿勢、睡眠的資料、繪製範圍與四個繪製 shader。

## 不需要復刻

### 4. Play 中編輯材質立即生效

- **提交**：`d46d744`、`7bdab0a`（都是 2026-11-28）。
- **改了什麼**：舊套件的執行用材質只在建立時複製一次，Play 中修改來源材質要重新 Play 才看得到。`d46d744` 改成在編輯器中每幀檢查並重建；`7bdab0a` 改成聽編輯器的變更事件，每幀不再做任何檢查。
- **為什麼改**：提交訊息記錄：Play 中調整材質看不到結果；之後為了不在每幀執行而改用事件。
- **Motion 現況**：已有，做法不同。`PhysicsParticleRenderer.PrepareMaterial` 在編輯器中每次繪製都把來源材質的屬性複製到執行用材質，外觀換成另一個材質時會重建。
- **是否需要復刻**：不需要，功能已經有。Motion 在編輯器中每幀複製一次屬性，只影響編輯器，不影響 build；要不要改成事件驅動屬於效能改善，不在這份清單內。
- **已補齊驗證（2026-12-27）**：`PhysicsParticleRenderer.PrepareMaterial` 已加上 `source.shader` 變更時重建執行用材質，並於 `PhysicsParticleRendererTests` 驗證通過。

### 5. 重用驅動器的三項修正

- **提交**：`df43678`（2026-11-16）、`1307b83`、`8b23eaa`（都是 2026-11-27）。
- **改了什麼**：
  - `df43678`：場景中沒有預設停用的物體時，不再讀取求解器的 singleton。訊息只寫「Update」；這個提交在舊套件只改了這一處。
  - `1307b83`：重用驅動器的隱藏物件在離開 Play 後不會被銷毀，關閉 domain reload 時每次 Play 累積一個；它們持續讀取求解器的 singleton，而讀取會自動建立求解器，於是沒有求解器的場景也冒出一個。改成 Play 結束時會被清掉的物件，並在讀取前先確認求解器存在。
  - `8b23eaa`：預設停用的物體在配置期間會被移到約 170 km 外，配置完再移回。移回的判斷原本比對世界座標，船被其他元件移動後判斷失敗，網子留在遠處不出現。改成比對父物件空間的位置。
- **為什麼改**：`df43678` 未記錄；另外兩項的提交訊息有記錄，如上。
- **Motion 現況**：沒有這個機制。三項修正都來自第三方求解器的兩個限制：singleton 一讀就自動建立，以及只能新增、不能移除粒子，所以要「先配置、再重用」。Motion 的世界沒有 singleton，也不會自動建立（[ParticleWorld 明確的世界（WORLD-01）](ParticleWorld.md#明確的世界world-01)）；預設停用的來源第一次啟用時才配置，不需要暫時啟用或搬到遠處（[來源的啟用與停用（WORLD-08）](ParticleWorld.md#來源的啟用與停用world-08)）。`Runtime/Particles` 沒有隱藏的常駐 GameObject，也沒有載入時自動執行的程式。
- **是否需要復刻**：不需要，問題的來源在 Motion 不存在。

### 6. 以組件名稱引用第三方求解器

- **提交**：`3cfd209`（2026-11-27）。
- **改了什麼**：第三方求解器的原始碼不再放在舊套件內，改由使用端專案以名為 `UnifiedSolver` 的組件提供，舊套件的組件定義以名稱引用它。
- **為什麼改**：提交訊息記錄：那是別人的程式，不放進 Yu5h1Lib 的 repository。
- **Motion 現況**：`Yu5h1Lib.Motion.Particles.asmdef` 沒有引用任何組件，Motion package 不使用第三方求解器。
- **是否需要復刻**：不需要。

### 7. Unity 6000.6 的相容修正

- **提交**：`08e59ad`（2026-11-16）、`daa797f`（2026-12-02）。
- **改了什麼**：
  - `08e59ad`：魚的每實體資料有一個欄位在 6000.6 變成 8 bytes，結構超過宣告的 64 bytes，上傳時出錯；改回 4 bytes 的整數。這一項已記在遷移計畫第 4 階段的〈魚群對照與復刻場景〉。
  - `daa797f`：第 4 項的編輯器變更事件用到兩個在 6000.6 變成錯誤的 API，改用兩個版本都有的寫法。
- **為什麼改**：提交訊息記錄：在 Unity 6000.6 無法上傳或無法編譯；6000.3（BonghuoVR）的行為不變。
- **Motion 現況**：`Runtime/Particles` 與 `Editor/Particles` 沒有用到這些 API，也沒有用編輯器變更事件。
- **是否需要復刻**：不需要。

## 已定案決策（2026-12-27 使用者決定）

1. **Motion package 正式依賴 URP。** `Packages/Motion/package.json` 宣告依賴 `com.unity.render-pipelines.universal`（`17.3.0`，對應最舊支援編輯器 Unity 6000.3.9f1 內建版本，並相容 6000.6.0f1 的 `17.6.0`）；魚身（`ParticleArticulatedMesh.shader`）與剛體碎片預設 shader（`ParticleRigidMesh.shader`）直接使用 URP ShaderLibrary，並透過 `_ParticleRenderingLayerMask` 支援 Light Layers 光照過濾，同時保留 VR Single Pass Instanced 與 Multiview（[ParticleRendering 1.2.0](ParticleRendering.md)）。
2. **模擬原點由 `ParticleWorld` 提供。** `ParticleWorld` 擁有世界座標下的 `SimulationOrigin` 與步驟邊界原子平移（Rebase）機制及 `OriginRebased` 事件（[ParticleWorld 1.4.0 WORLD-17](ParticleWorld.md#模擬原點與平移world-17)、[ParticleSolver 1.3.0](ParticleSolver.md#單位與座標)、[ParticleExtensions 1.4.0](ParticleExtensions.md)）：對外 API、碰撞體、介質、錨定／抓取、發射器與非同步讀回維持世界座標，GPU 緩衝區存放相對模擬原點的位置，四個繪製 shader 在 GPU 端加回 `_SimulationOrigin`。原點何時跟隨船隻或場景移動由消費端（如 BonghuoVR）呼叫 `SimulationOrigin`／`SetSimulationOrigin` 決定。
