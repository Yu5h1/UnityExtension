# Vector 多骨權重角色的幾何切割與三種物理

**從這裡開始**　儲存場景，在 **Tools → Yu5h1Lib → Fragments → Create Weighted Character Sample** 產生角色。開啟新建的 `Assets/Weighted Character/Weighted Character.unity`，按 **Play**。重複建立會使用新目錄。若要換成自己的角色，請看[自動切割封閉模型](Fragments.md#自動切割封閉模型)。

## 操作與判讀

本頁為原版 Parallel 的操作與量測基準。新版可在保留定格姿勢時切換成 Voronoi，實際片數和分組請看 [Vector 雙切法驗收](FragmentVoronoi.md)。

1. 看角色跑動，在手臂前伸時按 **Break**。觀察碎片從手臂和軀幹的當前位置散開，切面呈亮橘色，外表仍有服裝與面罩。按 **Reset** 恢復角色。
2. 按 **Strike** 切換出拳動畫，**Pause** 可以停在半途。再按 **Break**。肩肘應維持彎曲，沒有回到綁定姿勢。用 **Push** 檢查第二次受力，**Replay** 在碎片存在時可重播同一姿勢。
3. 在 **Run** 下選 **18%** → **Break**，接著選 **68%** → **Break**。腿與手臂須呈現相異的起始位置。百分比按鈕負責定格。每次切換物理後重選同一百分比，可比對各模式的擊破瞬間。
4. 破碎時切換模式，原來兩組應同時收回。**Reset** 後應只看到一個完整的角色並繼續動畫。退出播放，在 **Hierarchy → Vector** 確認單一 `FragmentEffect` 管理兩組。範例預選 Hybrid。

| 模式 | 主要 12 片 | 細節 12 片 | 選用建議 |
| --- | --- | --- | --- |
| Rigidbody | 原生 3D 剛體 | 原生 3D 剛體 | 本角色優先選用。適合要參與 Unity 玩法碰撞的碎片。 |
| Physics Particles | 四點粒子代理 | 四點粒子代理 | 適合使用粒子世界的視覺碎屑。先在目標硬體量測。 |
| Hybrid | 原生 3D 剛體 | 四點粒子代理 | 大件參與玩法，小件使用粒子。兩套物理各有地板，兩組之間沒有跨系統碰撞。 |

## 從模型到擊破

- 範例使用 AnimationEditor 的 `samples/face-character.glb`（檔案版本 `3e727ac7134869a8bf68cf1d9945da88d1dc9e38`）。保留身體與頭部的原始三角面、83 骨階層、綁定矩陣及各點權重。兩個網格合為一個來源，12 組外觀資料整理為兩個外表材質槽並製作 UV0 與貼圖。橘色 `Coral core` 為獨立第三槽。Run 與 Strike 分別來自 `samples/motion/run.glb` 與 `attack-light.glb`，按骨名配對，角色原地播放。
- 2,858 個頂點中，按大於 0.0001 的權重計算，單骨 1,002 點、雙骨 1,407 點、三骨 327 點、四骨 122 點。共 1,856 點由多骨共同變形。範例資料已隨套件提供。若要重建，在 UnityExtension 根目錄以 Python 3.10 以上執行 `python -B Packages/Motion/Samples~/FragmentBenchmark/pack_cut_sample.py <AnimationEditor/samples> <新檔.bytes>`。此工具專供這個樣本。一般角色直接使用 Inspector。
- Editor 在未變形的模型空間依連通體切割。沿各閉體的最長軸平行下刀、接合截線並三角化，以相反繞序封住相鄰兩片。切面和外表分開存法線與 UV。以局部包圍盒體積排序分組。這次由 5 個閉體產生 24 片。獨立小件可能不需要切面。一次切開多條肢體時，實際片數可超過目標。
- 每個新頂點保留來源三角形和重心座標。命中時對當下動畫做一次 `SkinnedMeshRenderer.BakeMesh`，兩組從同一份快照重建外表與封口。多骨混合已包含在快照中，切點在變形後的三角形上插值。離開角色後，各片固定這次的形狀並由各自的物理系統接管。與[逐骨拆分的 Relay](FragmentSkinPerformance.md)共用池化及回收流程。
- 本場景的 Body Budget 為 24，粒子世界容量為 128。每片用置中盒近似。自動切割資料啟用 `fitParticleProxy`，當某軸尺寸超出原配置 5% 加浮點容差，會在啟動前替換該片的四點配置，沿用池內的物件與網格。舊版固定配置超限會取消並還原角色。這能防止沿用前一姿勢的錯誤形狀，也會增加重配成本。

自動切割限可讀、能閉合的三角網格。需要一致的面向、接縫位置、骨權重與 Blend Shape 位移。開口衣物、重疊或非流形面、無法安全封口的巢狀輪廓，請先修模或改用手動預切。UV6、UV7 供來源對應。動畫極度擠壓、折返或模型自交仍可能導致切面折疊。請逐段檢查自己的動畫，特別是肘、膝與肩。此範例只驗證靜態地板和追加推力，未驗證任意形狀接觸或高速連續碰撞。

## 驗證結果

Unity 6000.6.0f1 的 EditMode 208/208、PlayMode 28/28 通過。涵蓋封口方向與體積、硬邊與材質接縫、六權重接縫、Blend Shape 多幀、錯誤輸入、重新烘焙與重開場景、舊版資料、退化切面、回收與粒子接觸。六權重使用合成測試網格，實際角色最多四權重。

| 確認項目 | 實測 |
| --- | --- |
| 來源覆蓋 | 5,024 個原始三角形中 688 個被切分，外表共 6,400 面。逐原始面檢查重心座標下的面積與重疊，最大覆蓋偏差 8.95 × 10⁻⁸ 以內，最大重疊 2.99 × 10⁻⁸ 以內，UV0 最大誤差 0。 |
| 封口 | 1,300 個內面三角形，對應 650 對方向相反的三角形，其中 191 對跨組。固定姿勢與交替測項紀錄的最大接縫距離 0.000094 mm。 |
| 多骨姿勢 | 用另一次獨立的 BakeMesh 快照逐點比對外表和內面。每個測項取混合權重點與只跟隨最大權重骨骼時的最大差距，再取最小值，仍有 48.67 mm。兩個固定姿勢的最大點距為 359.43 mm。 |
| 整段動畫 | Run、Strike 各等距取 32 個姿勢，三種模式每次啟動共 192 次擊破。最大頂點誤差分別為 0.000137 與 0.000085 mm，門檻 0.1 mm。每次只有一次來源取樣，24 片齊全，重置後粒子活動數為 0。 |
| 運動與回收 | 三種模式均 24/24 移動超過 1 cm，追加推力後 24/24 上升超過 2 cm，測得最低片中心在地板上方至少 1.865 mm。回收後活動片數為 0。粒子重借後抽查第一步最大位移 82.1 mm 以內，門檻 250 mm。 |

**效能**　Windows x64 IL2CPP 非開發版、Direct3D 11、Ryzen 7 7800X3D、RTX 5060 Ti、1152 × 720，關閉垂直同步。每幀模擬 20 ms。下表為實際經過的毫秒數，含渲染和排程。重播呼叫與交替擊破只量 CPU 呼叫耗時。各姿勢、預熱、首次擊破及讀回詳見[完整數據](FragmentCutPerformance.csv)。

| 模式 | 一般幀 p50 | 一般幀 p95 | 連續重播整幀 p95 | 重播呼叫 p95 | 異姿勢擊破平均 | 讀回落後 p95 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Rigidbody | 0.428 | 0.709 | 2.379 | 1.928 | 1.598 | 無 |
| Physics Particles | 0.554 | 1.019 | 2.334 | 1.858 | 1.636 | 3 步 |
| Hybrid | 0.519 | 0.934 | 2.502 | 1.971 | 1.636 | 3 步 |

- 三次啟動輪換第一個模式，各跑 Run 的 18% 和 68%。每一組合一般播放 3 趟，每趟 120 幀，第 0 幀擊破，第 80 幀追加推力。再連續 100 幀每幀重播。各模式共 2,160 個一般幀與 600 個重播幀，三模式共 8,280 幀。p95 取排序後第 95 百分位，表中合併兩個姿勢。
- 異姿勢測試另做，每種模式 72 次交替擊破。全粒子重配 792 片次，Hybrid 重配 288 片次。計時停止後才等待讀回，避免把驗證同步算進呼叫。一般播放每個粒子模式各有 2,106 筆有效讀回落後樣本。連續重播會取消前一輪，不保證每個姿勢都已顯示。這些數值無法單獨推算 GPU 核心耗時。
- 24 片的結果支持優先使用 Rigidbody。全粒子在連續重播的 p95 整幀快約 0.045 ms，優勢很小，一般播放則較慢。Hybrid 適合需要分開處理玩法和細節的場景。其他角色、數量與硬體需另量。
- 另以 D3D11、預設 D3D12 各跑含截圖的驗證，未混入上表。兩次都完成且 `Done errors=0`。D3D12 啟動日誌有一筆 `failed to query info queue interface (0x80004002)`，無法藉該介面確認額外的圖形診斷。

## 重現效能測試

1. 在獨立測試專案產生 Vector。把 [FragmentSkinBenchmark.cs](../Samples~/FragmentBenchmark/FragmentSkinBenchmark.cs) 和 [FragmentSkinCutProof.cs](../Samples~/FragmentBenchmark/FragmentSkinCutProof.cs) 複製到該專案的 Assets。將新場景排在 Build Profiles 的第 0 個。測試程式會讀取 UV6 和 UV7，建置這個測試版時關閉 **Optimize Mesh Data**。
2. 建置 Windows x64、IL2CPP、非 Development Build 的 `Vector.exe`。保留正常渲染。用 PowerShell 從建置目錄執行，每輪使用新的輸出檔名。

   ```powershell
   foreach ($i in 0..2) {
       .\Vector.exe -force-d3d11 -screen-fullscreen 0 -screen-width 1152 -screen-height 720 -logFile "$PWD/case-$i.log" -fragmentSkinCuts -fragmentSkinBenchmark "$PWD/case-$i.csv" -fragmentFirst $i | Out-Host
       if ($LASTEXITCODE -ne 0) { throw "See case-$i.log" }
   }
   ```

3. 保留每回的 `.csv`、`.csv.proof.csv`、`.log`。用 [summarize_skin.py](../Samples~/FragmentBenchmark/summarize_skin.py) 執行 `python -B <工具路徑>/summarize_skin.py case-0.csv case-1.csv case-2.csv`。輸出三列合併結果與六列分姿勢結果。需要截圖時另跑一輪並加 `-fragmentSkinShots`。直接試玩不帶參數。
