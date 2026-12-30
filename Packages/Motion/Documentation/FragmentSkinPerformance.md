# Relay 蒙皮角色碎片驗收

## 開啟角色

1. 在 Unity 6000.6.0f1 開啟含 common 與 Motion 的專案，使用 Built-in 或 URP，儲存目前場景。
2. **Tools → Yu5h1Lib → Fragments → Create Skinned Character Sample**。第一次會建立 `Assets/Fragment Character/Fragment Character.unity` 和配套資產。再次建立會使用新資料夾。場景不依賴 KFC 或木箱。
3. 打開 **Game** → **Play**。預設 **Hybrid**，Relay 在場中央跑步。左上顯示播放狀態、動畫進度及兩組片數。需要 Compute Shader 和非同步 GPU 讀回的模式請用支援的桌面裝置。
4. 選 **Hierarchy → Relay**。只有一個 `SkinnedMeshRenderer` 和一個 `FragmentEffect`。主組 Body 和附加組 Details 共用來源、命中、動畫快照、播放及回收事件。兩組都必選，各預熱並保留一套。場地上限是 128 個四點剛體，單次命中的物理預算是 47 片。

## 比對動作和碎片

| 操作 | 預期結果 |
| --- | --- |
| **Run → Pause → Resume** | 定格和繼續跑步。進度條隨動畫循環。 |
| 動畫播放中按 **Break** | 只剩碎片，頭盔、軀幹和四肢從當前位置散開。沒有完整角色重疊或跳回綁定姿勢。鏡頭升高顯示落點。 |
| 等約 3 秒 → **Push → Replay** | 所有碎片再受向上推力。重播回收上一套，從同一姿勢重新擊破。 |
| **Reset → Strike → Break** | 角色恢復，改播出拳。在出拳途中擊破時，手臂按當時的角度分離。 |
| 選物理模式 → **Run → 18% → Break**，再試 **68% → Break** | 兩次手腳位置不同。三個模式在同一百分比的起始姿勢應相同。每次切換模式先回收，再選百分比。 |
| 破碎中依序切換三種模式，每次再擊破，最後 **Reset** | 每次只出現一個完整角色或一套 47 片。無舊片停留，無錯誤訊息。 |

| 模式 | 主體 15 片 | 手部 32 片 | 適用情境 |
| --- | --- | --- | --- |
| Rigidbody | 原生 | 原生 | 需要完整 Unity 接觸和遊戲碰撞事件。範例主體使用 Continuous，手部使用 Continuous Speculative。 |
| Physics Particles | 四點 | 四點 | 同一個 Motion 世界的近剛性碎屑。使用簡化代理與非同步讀回。 |
| Hybrid（展示預設） | 原生 | 四點 | 主體需要原生碰撞，手部小片只做視覺表現。兩套系統各自接觸地面，彼此不交換力。 |

## 模型與範圍

角色使用專案的 [punch-character.glb](../../AssetIO/Tests/Data~/punch-character.glb)，保留原有 62 根骨骼、1,200 個頂點和 2,160 個三角面，另加頭盔、護甲與配色。完成後有 2,192 個頂點、4,020 個三角面。兩段骨骼動畫取自 AnimationEditor 的 `samples/motion/run.glb` 和 `attack-light.glb`（`168ded8d`），移除根節點位移以原地播放。範例使用 Unity AnimationClip 直接取樣。

此角色每個頂點只受一根骨骼控制，生成器依骨骼分片，最長邊小於 14 公分的片歸入手部組。一般角色仍須[製作未變形的預切組](Fragments.md#製作自己的角色)。本例沒有驗證布料、任意多骨權重的軟組織、動態切面封口或任意形狀的連續碰撞。

Editor 讀取隨套件附帶的 `FragmentSkinCharacter.bytes`。如要重製，從 UnityExtension 根目錄用 Python 3.10 以上執行 [pack_skin_sample.py](../Samples~/FragmentBenchmark/pack_skin_sample.py)，依序傳入上述 motion 資料夾及新的輸出檔名。只接受本例的 GLB 結構。

## 驗證結果

2026-12-30，Unity 6000.6.0f1，Windows x64 IL2CPP，Ryzen 7 7800X3D、GeForce RTX 5060 Ti。D3D11、1152 × 720、關閉垂直同步與幀率上限。使用同一個場景與 Player，三次啟動輪換首個模式，各測 Run 18% 與 68%。完整分姿勢數值見[九列摘要](FragmentSkinPerformance.csv)。

另以預設 D3D12 跑完功能測試，未混入下表。啟動日誌有一次 `failed to query info queue interface (0x80004002)`。角色畫面正常，所有斷言通過，程式結束碼為 0。

**這個規模的一般播放優先選 Rigidbody**。Hybrid 預設展示如何分派群組。重複每幀擊破時，Physics Particles 的整幀 p95 較低。此結果僅適用於這個角色和測試平台。

| 模式 | 一般幀 p50 | 一般幀 p95 | 一般幀 p99 | 每幀重播 p95 | Replay 呼叫 p95 | BakeMesh p95 | 姿勢延遲 p95 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Rigidbody | 0.373 | 0.519 | 0.858 | 1.411 | 0.780 | 0.036 | 無讀回 |
| Physics Particles | 0.658 | 0.911 | 1.106 | 1.226 | 0.598 | 0.037 | 3 步 |
| Hybrid | 0.569 | 0.789 | 0.992 | 1.253 | 0.684 | 0.036 | 3 步 |

- 時間單位為 ms，百分位按樣本數乘比例後向上取整。每個模式有 2,160 個一般幀（6 組 × 3 輪 × 120 幀）及 600 個連續重播幀（6 組 × 100 幀）。每幀推進 20 ms 模擬時間。一般幀每輪在首幀擊破，幀索引 80 時追加推力。重播每幀回收再擊破同一角色，未等待新姿勢讀回。較低的重播成本無法證明 GPU 已逐次顯示每個新姿勢。
- 整幀時間包含繪製、排程與非同步讀回相關開銷。Replay 和 BakeMesh 是重播幀內的 CPU 呼叫時間。BakeMesh 只量來源快照，逐片更新另計。無法由此推算純 GPU 執行時間。一般幀每個使用 GPU 的模式各收到 2,106 個可比較的姿勢延遲樣本。3 步相當於 60 ms 模擬時間，可能看到細片稍晚跟上。
- 量測前先暫停元件的自動預熱，選好模式再啟用。6 次分場景預熱範圍為 Rigidbody 0.51～2.74 ms、Physics Particles 1.59～5.61 ms、Hybrid 1.12～5.75 ms。另以正常啟動驗證預設 Hybrid 及同一實例切換。場景重載和程式啟動成本不列入一般幀。
- 18 組驗證均在跑步中及固定姿勢下擊破。將兩組全部三角面與獨立 `BakeMesh` 世界座標逐面一對一比對，保留繞序。兩個固定姿勢最大頂點差 0.359 m，擊破重建最大誤差 0.000133 mm。正常啟動後在出拳中依序擊破 Hybrid、Rigidbody、Physics Particles、Hybrid，最大誤差 0.000068 mm。
- 每組第 15 步全部 47 片位移超過 1 cm。第 150 步推動後，15 步內所有片皆上升超過 2 cm。驗證期間最低中心高度分別為 3.042、4.976、3.045 mm。這是碎片中心對靜態地面的量測，網格邊緣及碰撞盒仍可能相交。驗證會同步讀回，計時迴圈則保持非同步。
- 每次播放來源只取樣一次，兩組各取一套。重播使用相同根物件，舊播放識別無法取消新一輪。回收後兩組各有一套可用，活動片數為零。保留中的粒子槽仍屬池內資源。

## 重跑 Player

1. 在獨立專案建立上方角色場景，將 [FragmentSkinBenchmark.cs](../Samples~/FragmentBenchmark/FragmentSkinBenchmark.cs) 及 [FragmentSkinCutProof.cs](../Samples~/FragmentBenchmark/FragmentSkinCutProof.cs) 複製至 Assets。把角色場景放在 Build Profiles 的場景清單首位。選 Windows x64 → IL2CPP → 關閉 Development Build → **Build**，輸出為 `Relay.exe`。Relay 保留原有參數。多骨權重場景的額外參數見 [Vector 驗收](FragmentCutPerformance.md)。
2. 進入建置目錄。使用新的檔名前綴，在 PowerShell 依序執行下列指令。每輪結束後應看到日誌 `[SkinBench] Done errors=0`。確認三個 CSV 各有 2,760 列資料，三個 proof 各有 6 列。

   ```powershell
   foreach ($i in 0..2) {
       .\Relay.exe -force-d3d11 -screen-fullscreen 0 -screen-width 1152 -screen-height 720 -logFile "$PWD/case-$i.log" -fragmentSkinBenchmark "$PWD/case-$i.csv" -fragmentFirst $i | Out-Host
       if ($LASTEXITCODE -ne 0) { throw "See case-$i.log" }
   }
   ```
3. 從建置目錄執行 `python <工具路徑>/summarize_skin.py case-0.csv case-1.csv case-2.csv`，使用[彙整工具](../Samples~/FragmentBenchmark/summarize_skin.py)檢查完整性和輸出九列結果。截圖請另外跑一次並使用不同檔名，追加 `-fragmentSkinShots`。正式使用不需要帶任何參數。
