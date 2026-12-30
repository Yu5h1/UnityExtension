# 依撞擊位置改變 Voronoi 碎片大小

Kiln 和 Vector 都能用滑鼠左鍵點完整模型。擊中表面後，從五套已封口的預切網格挑最近一套，整個模型一起碎裂。裂紋在該區附近較密。實際命中點用於發射，兩個很靠近的點可能共用同一套幾何。若要只挖掉局部、留下碰撞缺口或連續擊穿，這個展示不涵蓋那種行為。

## 操作展示

先儲存場景。在 **Tools → Yu5h1Lib → Fragments** 選下列任一項建立新版場景，按 **Play**。初始為 Hybrid。

| 選單 | 先試 | 再試 |
| --- | --- | --- |
| **Create Static Mesh Sample** | **Vessel** 點上緣，左側 **LOCAL VORONOI** 應顯示 **Impact / Top**。看分離瞬間的細片 | **Reset** 後點底部或左右側。切到 **Basalt**，重試 **Center / Top / Base / Left / Right** |
| **Create Weighted Character Sample** | **Run → 18%** 點頭。**Reset → Strike → 68%** 點胸前 | 在播放中的角色點可見的手臂或腿。依表面可能選到 **Chest / Head / Left arm / Right arm / Leg**。手臂擋住身體時應先打到手臂 |

- 碎片還在場上時用 **Push** 加力、**Replay** 重播相同射線。**Reset** 收回兩組，之後能重新瞄準。背景和控制面板不觸發模型命中。
- 右上角切換 **Rigidbody**、**Physics Particles**、**Hybrid**。Hybrid 的主組用原生剛體，細節組用粒子。兩組和各自的地面碰撞，跨物理世界沒有互撞。
- **BREAK METHOD → Break** 仍使用[整體切法](FragmentVoronoi.md)。點模型永遠選局部 Voronoi。舊場景沒有預切中心時，既有操作保持原樣。要試新功能請另建場景。

## 製作自己的預切

1. 按[自動切割封閉模型](Fragments.md#自動切割封閉模型)配置 **Source**、**Interior Material** 與兩個必要群組。初次製作可先用 **Cut and Bake Two Groups**，再設定兩組物理及 **Particle World**。手動預切若沒有對應的來源網格和兩個必要群組，請保留原有播放方式。
2. 在 **Fragment Effect → Cut by Geometry → Method → Voronoi** 選 **Distribution**。**Uniform** 沿用舊取樣，**Random** 增加自然疏密差，**Radial** 讓指定範圍較密。固定 **Cut Seed** 可重現分布。**Min Spacing** 是種子最小間距，0 不限制。若配置無解，縮短間距或降低片數。
3. 選 **Radial**，調整 **Radius**、**Concentration**（0 至 1）及 **Falloff**。曲線橫軸是距離除以半徑，空曲線預設線性遞減。影響範圍和中心使用來源網格本地座標，角色用變形前的網格。演算法保留一部分種子涵蓋其他區域，依受影響的閉體調整配額。
4. 只要固定破口時，設定 **Single Cut Center** 和 **Target Pieces**，使用 **Preview Cut**，再按 **Cut and Bake Two Groups**。這會重新配置一般群組。若只想新增多套局部碎裂，跳過這一步。
5. 用 **Add Center at Single Cut Center** 加入中心，在 **Edit / Preview** 選 **Impact 1** 等項目。於 **Scene** 移動控制點並調半徑，或直接編輯 **Impact Centers**。按 **Snap Selected Center to Surface** 讓選中點貼齊來源。各中心須不同，半徑、曲線、種子和 **Pieces per Variant** 共用。逐點 **Preview Cut** 查看分布與實際片數。
6. 按 **Bake Impact Variants**。所有中心成功才替換元件上的 Variant，保留一般群組、原物理和舊資產。失敗會移除本次未完成的新資產。檢查 **Body Budget** 及粒子容量，儲存場景。凹面或分離區域可能使實際片數高於目標。修改來源或中心後請重新烘焙。

| 展示 | 種子 | 半徑 | 集中度 | 每套目標 | 實際片數 | 五套資產 MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Vessel | 1234 | 0.55 | 0.9 | 16 | 16–17 | 4.25 |
| Basalt | 1234 | 0.70 | 0.8 | 16 | 16 | 1.96 |
| Vector | 1234 | 0.26 | 1 | 44 | 49–50 | 31.02 |

資產大小為此專案各自 `Impact variants` 目錄排除 `.meta` 的磁碟總量。Editor 產出含一般切法的完整 Kiln 場景約 14.88 秒、Vector 約 21.12 秒，單次測量。每增加一個中心都會增加資產和載入需求。

## 接入互動事件

[製作入口](../Editor/Fragments/FragmentVariantAuthoring.cs)為 `FragmentCutAuthoring.BakeVariants`，同一套流程支援 MeshRenderer 和 SkinnedMeshRenderer。[播放入口](../Runtime/Fragments/FragmentVariant.cs)沿用單一 FragmentEffect，傳入事先填好的 FragmentHit。

| 呼叫方式 | 用途 |
| --- | --- |
| `effect.TryPlayNearest(ray, ref hit, out playback, commit)` | 在這個來源上找第一個正面命中，回填世界座標與法線。未命中時回傳 false 且 LastError 為空。場景中其他遮蔽物由呼叫端過濾 |
| `effect.TryPlayNearest(hit, out playback, commit)` | 由碰撞事件的世界座標找最近表面，保留傳入的發射資料 |
| `effect.TryPlayVariant(index, hit, out playback, commit)` | 指定要重播的幾何，仍取樣當下姿勢 |
| `LastVariantIndex`、`LastImpactLocal`、`GetPlaybackData(group)` | 讀取上次成功選擇、映射後的命中點與實際群組資料。一般播放的索引為 −1 |

射線以當下三角面測試，透過重心座標映回原始網格，按本地直線距離選最近中心，同距取第一個。角色每次擊破只需一次姿勢取樣，兩組共用，測試程式另獨立取樣作比對。來源網格必須可讀，執行期快取原始拓撲，請勿原地改寫頂點與索引。命中時要走訪來源三角面，高面數模型應另量成本。

一般播放繼續使用原場景池。局部播放只為此元件保留最近一套兩組實例，重播重用相同的根物件。換套或改回一般播放會停止使用舊池，已歸還的立即釋放，仍在使用的於歸還時釋放。**Reset** 會回收，`Release()` 可釋放這套預留容量。換套仍有建立實例的成本，五套的預切資產也會隨引用保留。

## 驗證結果

Unity 6000.6.0f1，Windows x64 非開發版 IL2CPP，Ryzen 7 7800X3D、RTX 5060 Ti、D3D11、1152 × 720，關閉 VSync。兩個展示各啟動三次，輪換起始物理和第一個命中區域。每輪五區 × 三種物理，Kiln 測兩個模型，Vector 測 Run 18% 和 Strike 68%。共 180 次計時命中、18,000 個一般幀和 7,200 次重播。另測 18 次持續播放中的胸口擊破。

### 局部碎片有多小

測試從螢幕座標走展示的 `StrikeAtScreen`，以可見且非掠射的正面三角形重心瞄準。在變形前空間，按各片體積質心到**實際命中點**的距離排序，近端與遠端各取總數除以三後向下取整，其餘放在中段。用封口網格三角形累加有向四面體體積，每區取平均。下表以範例 1 單位等於 1 公尺換算，再對五個點等權平均。偏移是命中點與所選預切中心之間的距離。

| 模型與姿勢 | 近 cm³ | 中 cm³ | 遠 cm³ | 最大偏移 mm |
| --- | ---: | ---: | ---: | ---: |
| Vessel | 11489.2 | 44405.9 | 130964.1 | 41.90 |
| Basalt | 25640.0 | 84730.0 | 201908.9 | 79.45 |
| Vector Run | 86.1 | 1342.6 | 2346.3 | 47.08 |
| Vector Strike | 164.9 | 1350.8 | 2259.5 | 134.82 |

**20 組指定命中各自都符合近 < 中 < 遠**，三種物理與三輪重測的每組體積相同。初版 Vector 目標 32、半徑 0.42、集中度 0.8，兩種姿勢的胸部近端均大於遠端。調整布點與片數後，Strike 胸口仍是最接近界線的一組，平均體積約 612、1,522、1,675 cm³。這項驗收不能推論到任意一點、逐片大小或動畫變形後的瞬間體積。

Vector 兩組共用一次姿勢取樣，定格比對最大位置誤差 0.000089 mm。動畫播放中另做的比對最大誤差 0.000067 mm。三種模式皆驗證群組資料、實體類型、移動、追加推力、遮罩和背景、重播根物件不變、回收後來源恢復。截圖驗證另跑，瞄準與點擊放在同一幀，避免相機回位造成座標偏差。

### 效能與記憶體

每次命中量 100 個一般幀，第 71 幀追加推力，再連續 40 幀各重播一次。每幀模擬前進 20 ms。下表為 15 次換套呼叫的中位數，以及各次整幀 p95 再取中位數，單位 ms。整幀使用實際經過時間，包含渲染與物理。測試不強制等待 GPU 讀回，觀察到的最大讀回落後為 3 個模擬步。[完整彙整 CSV](FragmentImpact.csv)另含重播呼叫、姿勢與回收欄位。

| 展示 | 物理 | 換套呼叫 | 一般幀 p95 | 重播幀 p95 | 程序私有 MiB | 受控堆 MiB | 額外粒子槽上限 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Vessel | Rigidbody | 0.360 | 0.555 | 0.797 | 436.1 | 2.5 | 0 |
| Vessel | Physics Particles | 0.410 | 0.768 | 1.056 | 441.4 | 2.4 | 17 |
| Vessel | Hybrid | 0.445 | 0.711 | 0.913 | 442.8 | 2.3 | 8 |
| Basalt | Rigidbody | 0.275 | 0.579 | 0.708 | 445.4 | 2.5 | 0 |
| Basalt | Physics Particles | 0.295 | 0.717 | 0.993 | 444.9 | 2.4 | 16 |
| Basalt | Hybrid | 0.273 | 0.663 | 0.857 | 445.2 | 2.5 | 8 |
| Run | Rigidbody | 5.391 | 1.084 | 3.774 | 531.8 | 16.0 | 0 |
| Run | Physics Particles | 4.739 | 1.274 | 3.009 | 544.3 | 15.7 | 50 |
| Run | Hybrid | 4.744 | 1.170 | 3.206 | 537.4 | 16.1 | 25 |
| Strike | Rigidbody | 4.344 | 1.033 | 3.677 | 549.4 | 16.6 | 0 |
| Strike | Physics Particles | 4.565 | 1.274 | 2.932 | 548.7 | 15.7 | 50 |
| Strike | Hybrid | 4.676 | 1.239 | 3.125 | 546.4 | 16.1 | 25 |

- 在這些片數下，一般播放與 Kiln 重播以 Rigidbody 的整幀時間最低。Vector 每幀重播時，Physics Particles 的整幀時間最低。需要大塊參與玩法、細片只供表演時可選 Hybrid。這是小型展示的整幀比較，無法推估純 GPU 耗時。
- 程序私有量取 Windows Player 在換套前、啟動後、回收後的 Private Bytes 最大樣本。受控堆取回收後 `GC.GetTotalMemory(false)` 的最大樣本。涵蓋整個程序、驗證器及先前模式保留的資源，不能把模式間差額視為碎片淨用量，也沒有量到獨立顯存峰值。
- 180 次回收後活動粒子數皆為 0。每次都核對預留容量只增加當套所需槽位，包含一般池的基線會隨已用配方改變。每批五區結束呼叫 `Release()` 後回到該批基線。這驗證池與預留容量的上限，長時間記憶體趨勢仍需依實際遊戲負載量測。

### 舊版相容性與回歸

- 既有平行切法、Uniform Voronoi、手動預切、一般群組與原有序列化欄位保持可用。未設定 Variant 的元件照原本方式播放。KFC 2D 仍用 Rigidbody2D。AdapterFactory 及物理求解器未改動。
- 隔離專案重新讀取舊木箱、Kiln 和 Vector。原群組分別為 14＋32、8＋8 和 12＋12，既有輸入檢查通過。一般切法的 Kiln 兩模型與 Vector 兩動畫三種模式均完成切法往返。
- Unity 6000.6.0f1 完成 234 項 EditMode、32 項 PlayMode 測試。另以 2 個隔離測試重開場景進出 Play Mode，再建置 Windows Player。原先 Unity 會移除內部材質的發光關鍵字，造成預切資料過期。產生材質時同步清除 EmissiveIsBlack 後，兩個場景均保留發光與有效資料。Unity 6000.3.9f1 與 6000.6.0f1 的 Common、碎片執行期與 Editor 分別編譯通過。
- 在有渲染的測試版 Player 額外向 OnGUI 傳入整數像素的左鍵 MouseDown，確認 Kiln 命中 Center、Vector 命中 Head。批次 Editor 未產生這項測試要求的 Repaint，該輪沒有觸發點擊。實體滑鼠、手動拖曳 Scene 控制點留給操作驗收。

### 重現量測

1. 在隔離專案建立上述兩個場景，將 [FragmentBenchmark](../Samples~/FragmentBenchmark) 中的 `FragmentImpactBenchmark.cs`、`FragmentImpactProof.cs` 及 `FragmentSkinCutProof.cs` 放進 Assets。關閉 **Optimize Mesh Data** 以保留蒙皮資料。分別將目標場景放在 Build Profiles 第一個位置，建置 Windows x64 IL2CPP 至 `Kiln/Kiln.exe`、`Vector/Vector.exe`。
2. 在兩個建置資料夾的共同上層，以 PowerShell 執行下列步驟。每輪使用新的檔名。手動試玩請直接啟動執行檔，不帶參數。

```powershell
foreach ($i in 0..2) {
    foreach ($name in "Kiln", "Vector") {
        $path = Join-Path $PWD ($name.ToLowerInvariant() + "6-$i")
        if ((Test-Path "$path.csv") -or (Test-Path "$path.log")) { throw "Existing run $path" }
        $options = @("-force-d3d11", "-screen-fullscreen", "0", "-screen-width", "1152",
                     "-screen-height", "720", "-logFile", "$path.log", "-fragmentFirst", $i,
                     "-fragmentImpact", "$path.csv")
        & ".\$name\$name.exe" @options | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "See $path.log" }
    }
}
```

3. 保留六對 CSV 和 log，用 Python 3.10 以上執行 `python -B <工具目錄>/summarize_impacts.py . 6`。批次編號對應檔名。[檢查程式](../Samples~/FragmentBenchmark/summarize_impacts.py)核對裝置、分區體積、模式、讀回、回收及動畫證據，通過後輸出 12 列。另以新檔名加上 `-fragmentImpactShots` 可看 Hybrid 擊破前後畫面。截圖輪不納入計時。
