# Kiln 和 Vector 的 Parallel 與 Voronoi 切割

選 **Parallel** 可保留舊版沿最長軸分片的外觀。要做不規則陶片、石塊或角色碎片，選 **Voronoi**。需要固定木板方向、指定斷口或自訂碰撞形狀時，仍可用[手動預切](Fragments.md#製作預切組)。

## 直接比較切法

先儲存目前場景。從 **Tools → Yu5h1Lib → Fragments** 建立下列任一展示並按 **Play**。初始為 **Parallel** 和 **Hybrid**。左側 **BREAK METHOD** 控制 **Break** 按鈕使用的裂紋（舊版顯示 **CUT METHOD**），右上角選擇物理。展示切換的是預先烘焙的群組，擊破瞬間沒有重新切割。 新版另可[直接點模型，依位置選局部密度](FragmentImpact.md)。

| 選單與場景 | 操作 | 預期 |
| --- | --- | --- |
| Create Static Mesh Sample → Static Fragments | **Vessel → Break → Voronoi → Break**，再試 **Basalt** | 陶罐的金邊與彩繪留在外表，內面呈陶土色。石塊外側有礦脈，破口呈青綠色。切模型保留切法。兩種切法均為 8＋8 片。 |
| Create Weighted Character Sample → Weighted Character | **Strike → 18% → Break**，碎片還在時改選 **Voronoi** 並再次 **Break**。改試 **68%**、**Run** 及正常播放 | 切換後保留動作、暫停位置和物理模式。碎片從當前姿勢分開，露出橘色內面。Parallel 為 12＋12，Voronoi 為 13＋13。 |
| 兩個場景 | 依次選 **Rigidbody**、**Physics Particles**、**Hybrid**。各做 **Break → Push → Replay → Reset** | 能追加推力、重播和還原。飛散途中更換切法會先收回兩組，再顯示完整來源，不留舊碎片。 |

每個場景只有一個 `FragmentEffect`。主組放較大的半數，附加組放細節。Hybrid 將主組交給原生剛體、細節交給粒子世界。兩個世界各自和地板互動，彼此不互撞。粒子容量按可能停放的組合計算，當次物理物件預算則按實際啟用的片數設定。

## 製作自己的模型

1. 在 **MeshRenderer** 或 **SkinnedMeshRenderer** 的物件加入 **Fragment Effect**，選擇 **Source**。開啟來源網格的 **Read/Write**，準備封閉、方向一致的三角網格，每個外表材質槽指定已儲存的材質。詳見[網格、權重和 UV 條件](Fragments.md#自動切割封閉模型)。
2. 展開 **Cut by Geometry**，選 **Method**、**Target Pieces** 和 **Interior Material**。Voronoi 另有 **Cut Seed**。範例使用 1234，Kiln 目標 16，Vector 目標 24。製作亂數與發射亂數各自獨立。
3. 按 **Preview Cut**，用 **Separation** 和 **Rotation** 檢視來源空間的切面及實際片數。將間距調到 0 比對外形。調整種子後再預覽，改回原值可重現同一輸入的分割。預覽只用暫存網格，關閉後釋放。
4. 按 **Cut and Bake Two Groups**，如有配置先確認替換。每次會建立新資產並配置兩組原生 3D 剛體，保留原檔。取消或切割失敗時不替換原群組。再看 **Preview → Assembled**，按需求設定兩組 **Motion** 與 **Particle World**。在 Play Mode 觸發擊破，檢查真正的動畫與物理。
5. 需要在遊戲切換多套結果時，參考 [Kiln](../Runtime/Fragments/Demo/FragmentStaticDemo.cs) 與 [Vector](../Runtime/Fragments/Demo/FragmentSkinDemo.cs) 的 `SelectCut`。這是展示腳本提供的功能。舊場景、手動預切或替換過預設群組的展示會隱藏切法按鈕。另建新版場景即可取得完整配對。

兩種來源透過原有 Adapter 進入 [FragmentCutAuthoring](../Editor/Fragments/FragmentCutAuthoring.cs)。既有 Bake 簽名及枚舉值 0 走 Parallel。新增入口為 `Bake(renderer, inside, targetPieces, parent, method, seed)`。Inspector 的製作參數隨元件保存，執行期使用烘焙結果。未擴充 AdapterFactory。

### 幾何與動畫的界線

- Parallel 依包圍盒體積分組。Voronoi 在每個封閉體內至少放一個種子，按體積分配其餘種子，透過朝內的射線取樣。用種子對的垂直平分面裁切三維區域，相鄰片共用同一份反向繞序的封口，再按實體體積分組。凹形物件的一個區域可能分成數片，實際片數可超過目標。
- 一個閉體上限 128 個種子。碰到浮點精度下的退化交點或無法安全填補的切面，每個閉體按固定序列最多嘗試 8 次。開口、非流形或含巢狀洞的模型仍可能被拒絕。先修正模型，或降低目標片數、換種子再預覽。這是預切表演，命中點影響發射，不會即時沿撞點擴展裂紋。
- 靜態模板保留 UV0～7。蒙皮保留 UV0～5，UV6、UV7 存來源對應。表面沿用來源三角形及重心座標。完全位在模型內部的交點以所屬閉體的四個來源頂點加權重建，四個頂點可以各有不同骨骼權重。擊破時兩組共用一次姿勢取樣。極端折疊、自交或退化姿勢要用自己的動畫驗證。
- 碰撞採盒形或四點近似。陶片尖角、手指與細長碎片可能和代理有落差。這次驗證靜態地板與推力，沒有驗證任意網格碰撞、完整連續碰撞或材料應力。

## 驗證結果

Unity 6000.6.0f1 隔離專案的相關 EditMode 226/226、PlayMode 28/28 通過。Common、Motion Fragments Runtime 與 Editor 在 6000.3.9f1、6000.6.0f1 均編譯通過。既有手切木箱 14＋32、舊 Kiln 8＋8 與舊 Vector 12＋12 重開後資料有效，未要求重烘焙。舊版 Kiln 和 Vector 另以原場景重新建置 Windows Player，兩者均通過三種模式的播放與回收。

| 項目 | 實測 |
| --- | --- |
| 靜態封口 | Vessel 的 Parallel／Voronoi 封口三角形共 2,100／1,116 個，Basalt 共 660／592 個，均計兩側。原材質與模板網格保留，無姿勢取樣。 |
| 實際角色 | 83 骨、2,858 頂點，其中 1,856 點受多骨影響。Voronoi 的 24 個種子形成 26 片，封口共 1,340 個三角形，165 對跨越兩組。 |
| 純內點 | 角色主組 4 片的 40 筆封口頂點共用同一個內部交點，四個來源索引與權重一致。跨群組共用內點、整片只有內面及相近閉體反向變形另由[合成測試](../Tests/Editor/Fragments/FragmentVoronoiBindingTests.cs)覆蓋。 |
| 動畫 | 每輪以 Run 和 Strike 各 32 個姿勢掃過三種物理。對照另一次 BakeMesh，最大位置偏差為 Parallel 0.000137 mm、Voronoi 0.000134 mm。兩切法的量測姿勢接縫最大偏差均為 0.000094 mm。 |
| 回收 | 兩切法都驗證破碎途中往返切換。全部碎片有移動且可再受力，回收後活動數為 0。每個案例另做每幀重播。粒子姿勢讀回的 p95 落後 3 個模擬步。 |

### 效能比較

下表皆為 **p95 毫秒**，越低越好。P 為 Parallel，V 為 Voronoi。「一般」含發射、落地、追加推力和渲染。「重播」為連續每幀重播的整幀時間。「呼叫」只計重播當下 CPU 呼叫耗時。這些數字包含主機排程影響，無法直接當作 GPU 核心耗時。

| 模型 | 物理 | 一般 P | 一般 V | 重播 P | 重播 V | 呼叫 P | 呼叫 V |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Vessel | Rigidbody | 0.536 | 0.573 | 0.651 | 0.712 | 0.213 | 0.218 |
| Vessel | Physics Particles | 0.866 | 0.728 | 0.813 | 1.104 | 0.126 | 0.145 |
| Vessel | Hybrid | 0.677 | 0.709 | 0.860 | 0.886 | 0.181 | 0.170 |
| Basalt | Rigidbody | 0.568 | 0.562 | 0.670 | 0.706 | 0.200 | 0.217 |
| Basalt | Physics Particles | 0.695 | 0.743 | 0.881 | 1.087 | 0.141 | 0.127 |
| Basalt | Hybrid | 0.751 | 0.705 | 0.880 | 0.935 | 0.211 | 0.193 |
| Vector | Rigidbody | 0.740 | 0.730 | 2.462 | 2.587 | 1.978 | 2.038 |
| Vector | Physics Particles | 1.077 | 1.093 | 2.342 | 2.459 | 1.840 | 1.944 |
| Vector | Hybrid | 1.027 | 0.999 | 2.443 | 2.506 | 1.906 | 1.969 |

**選型建議**　這三個小型展示的一般播放皆以 Rigidbody 的整幀 p95 最低。連續重播時 Vector 的全粒子整幀較低，靜態模型雖然粒子呼叫較短，整幀仍以 Rigidbody 較低。需要主要碎塊參與玩法、細節進粒子世界時可用 Hybrid。角色兩種切法相差兩片，這份比較不能把差值全歸因於切割演算法。改用大型場景或其他硬體時請重測。

Windows x64、IL2CPP 非開發版、Ryzen 7 7800X3D、RTX 5060 Ti、D3D11、1152 × 720、VSync 關閉。每渲染幀推進 20 ms 模擬。兩個 Player 各兩種切法，輪換三種起始物理，共 12 次啟動、33,120 個計時幀。每個靜態模型每種組合 1,080 個一般幀與 300 個重播幀。Vector 合併 18% 和 68% 兩個姿勢，每組 2,160 個一般幀與 600 個重播幀。強制等候讀回和截圖另做，排除於表外。首次擊破、預熱、姿勢更新與重配詳見[完整彙整 CSV](FragmentVoronoi.csv)。

### 重現量測

1. 在隔離專案建兩個場景，將 [FragmentBenchmark](../Samples~/FragmentBenchmark) 中的 `FragmentStaticBenchmark.cs`、`FragmentSkinBenchmark.cs`、`FragmentSkinCutProof.cs` 放入 Assets。為讀取 UV6、UV7，關閉 **Optimize Mesh Data**。各自將目標場景放在 Build Profiles 第 0 個，按上述設定分別建置至 `Kiln/Kiln.exe`、`Vector/Vector.exe`。直接試玩不帶參數。
2. 在兩個建置資料夾的共同上層用 PowerShell 執行，使用尚未存在的檔名。另做畫面驗證可加入 `-fragmentStaticShots` 或 `-fragmentSkinShots`，必須使用其他檔名。

```powershell
foreach ($i in 0..2) {
    foreach ($name in "Kiln", "Vector") {
        $methods = if ($i -eq 1) { "v", "p" } else { "p", "v" }
        foreach ($method in $methods) {
            $prefix = if ($name -eq "Kiln") { "kil" } else { "vec" }
            $path = Join-Path $PWD "$prefix${method}1-$i"
            $options = @("-force-d3d11", "-screen-fullscreen", "0", "-screen-width", "1152",
                         "-screen-height", "720", "-logFile", "$path.log", "-fragmentFirst", $i)
            if ($method -eq "v") { $options += "-fragmentVoronoi" }
            if ($name -eq "Kiln") { $options += @("-fragmentStaticBenchmark", "$path.csv") }
            else { $options += @("-fragmentSkinCuts", "-fragmentSkinBenchmark", "$path.csv") }
            & ".\$name\$name.exe" @options | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "See $path.log" }
        }
    }
}
```

3. 保留每次啟動的 `.csv`、`.csv.proof.csv` 及 `.log`。使用 Python 3.10 以上執行 `python -B <工具目錄>/summarize_cuts.py . 1`。最後一個參數對應檔名中的批次編號。[彙整程式](../Samples~/FragmentBenchmark/summarize_cuts.py)核對裝置、切法、切換、姿勢掃描及每個模式的幀數後輸出 18 列。
