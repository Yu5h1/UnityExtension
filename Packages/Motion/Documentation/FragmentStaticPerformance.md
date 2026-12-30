# Kiln 靜態網格切割與三種物理模式

在 **Tools → Yu5h1Lib → Fragments → Create Static Mesh Sample** 建立範例。儲存目前場景後，開啟新產生的 `Assets/Static Fragments/Static Fragments.unity` 並按 **Play**。同名資料夾已存在時會使用新名稱。自己的模型請看[自動切割封閉模型](Fragments.md#自動切割封閉模型)。

## 先看切面與模型切換

1. **Vessel** → **Break**。藍釉彩繪與金色飾邊分屬兩個外表材質，切面使用橘色陶土。這是帶蓋的實心模型。
2. 陶片尚在空中時切到 **Basalt**。舊片應消失，顯示帶礦脈的完整玄武岩。按 **Break**，觀察青綠色切面和岩石外表。
3. 等落地後按 **Push**。觀察兩組片再次受力。**Replay** 重用預熱的碎片，**Reset** 還原完整物件。再切回 **Vessel**，檢查彩繪與陶土是否恢復。
4. 選 **Rigidbody**、**Physics Particles**、**Hybrid** 重複上面步驟。模型切換保留目前模式。初始形狀與切面相同，碰撞與落點可能有別。
5. 在 **Hierarchy → Kiln** 確認一個 MeshFilter、一個 MeshRenderer 和一個 FragmentEffect。兩組皆必要。切換模型會先回收舊片，再換入另一組資產。按鈕和模型切換屬於展示腳本，遊戲自行決定傷害、命中與顯示時機。

## 兩種來源共用的流程

以下數字與幾何描述為原版 Parallel 基準。新版場景新增切法按鈕，兩種切法在相同條件下的結果請看 [Kiln 與 Vector 對照](FragmentVoronoi.md)。

切割入口接受 MeshRenderer 或 SkinnedMeshRenderer。Editor 透過現有來源 Adapter 讀網格，用同一套幾何演算法分離封閉體、沿最長軸平行切割、建立相反繞序的封口，最後將內面材質加在所有外表材質之後。依局部包圍盒體積排序，較大的一半歸主組。每片建立置中的盒形碰撞代理，兩組分開烘焙。切割失敗時保留已接好的資料。

- **靜態模型**直接共用模板的網格，外表可保留 UV0～7，無蒙皮對應及姿勢取樣。
- **[動畫角色](FragmentCutPerformance.md)**用 UV6 和 UV7 存來源三角形與重心座標。每次命中只擷取一次姿勢，兩組共同使用。
- **[手動預切](Fragments.md#製作預切組)**保留木板方向、藝術家設計的斷口和自訂碰撞體。切割與手動製作均沿用同一個 FragmentEffect 的物理選擇、事件和回收。

兩個展示模型都設定 16 片，各 8＋8 片。陶罐和玄武岩利用不同輪廓與材質驗證切換。Parallel 產生平行片狀的斷面。若要不規則裂紋，選 Voronoi。自動切割適用於封閉、可讀的三角網格。任意開口、非流形面或無法安全封口的巢狀輪廓需先修模。實際片數可能超出目標，請按結果調整物理預算。

| 模式 | 主組 | 附加組 | 粒子代理 |
| --- | --- | --- | ---: |
| Rigidbody | 原生 3D 剛體 | 原生 3D 剛體 | 0 |
| Physics Particles | 四點粒子 | 四點粒子 | 16 |
| Hybrid | 原生 3D 剛體 | 四點粒子 | 8 |

Hybrid 的兩套物理各自與地板互動，兩套之間沒有互撞。四點代理和盒子都是近似形狀。這次量測涵蓋靜止地板及追加推力，無法代替任意物件、移動平台或跨系統碰撞的驗證。

## 驗證結果

- **相容性**　Unity 6000.3.9f1 和 6000.6.0f1 的碎片 Runtime、Editor 模組編譯均無錯誤或警告。Unity 6000.6.0f1 的 EditMode 213/213、PlayMode 28/28 通過。新增五項 Editor 測試涵蓋靜態雙材質、封口方向與面積、UV6 和 UV7 插值、失敗復原、預覽、不支援的來源與重開兩個模型的資料。
- **原始存檔**　從先前木箱、Vector 的展示資料夾複製舊場景與資產，未重新切割。更新前後都能開啟，主組資料版本仍為 1，未被判定為過期。木箱三種模式的 14 塊木板和 32 片木屑皆能受力及回收。Vector 使用 Run、Strike 各 32 個姿勢與三模式共 192 次擊破，最大頂點誤差 0.000137 mm。
- **兩個靜態模型**　陶罐有 2,100 個封口三角形，玄武岩有 660 個，計入兩側。每次各有 16 個原生或粒子代理，逐片比對模板網格、材質與初始位置，起始最大頂點誤差以 mm 輸出至小數第六位皆為 0。每組的 16 片在第 15 步均已移動超過 1 cm，第 150 步追加推力後 15 步內均上升超過 2 cm。逐片抽查重借結果，均指向相同的剛體及模板網格，舊播放識別無法取消新播放。切換模型或模式後舊群組已收回。回收後活動數、蒙皮取樣與粒子尺寸重配皆為 0。預熱保留槽不計入活動數。
- **薄片接觸**　使用離散偵測時，陶罐第 2 片在全剛體和 Hybrid 都於第 36 步低於地板 1.894 mm。對照測試只更改新生成靜態模板的原生剛體為 **Continuous Speculative**，移除展示端逐次調整。兩模型三模式均通過原本的 1 mm 判定。正式測試核對初次擊破、重借和切換後原生剛體的偵測設定都與模板一致。此項量的是碎片中心位置，並未要求渲染網格的所有頂點都在地板上方。
- **顯示**　D3D11 與預設 D3D12 各跑一輪含畫面的測試，均驗證兩模型、三模式和互相切換，結束為 `Done errors=0`。D3D12 啟動仍有 `failed to query info queue interface (0x80004002)`，該介面無法提供額外圖形診斷。兩輪截圖不列入效能數據。

## 兩模型效能

Windows x64、Unity 6000.6.0f1、IL2CPP 非開發版、Direct3D 11、Ryzen 7 7800X3D、RTX 5060 Ti、1152 × 720。關閉垂直同步與操作列，每幀推進 20 ms 模擬時間。下表的幀時間是含渲染和排程的實際經過時間，單位為毫秒。重播呼叫是 CPU 執行 Replay 的時間。讀回落後以模擬步數計。

每一輪依序執行兩模型與三模式。輪換首個模式啟動三次，各組合在每次啟動量 3 趟 120 幀的一般播放（第 0 幀擊破、第 80 幀追加推力），再量連續 100 幀每幀重播。三次合計每個組合 1,080 個一般幀和 300 個重播幀，六組共 8,280 幀。合併原始幀再取百分位。運動驗證另行同步讀回 165 步，計時內不強制等待 GPU。讀回落後只取一般播放收到當輪結果後的樣本。高速重播會取消前一輪，不能保證每個姿勢都已顯示。

| 模型 | 模式 | 一般幀 p95 首組 | 一般幀 p95 複測 | 重播整幀 p95 首組 | 重播整幀 p95 複測 |
| --- | --- | ---: | ---: | ---: | ---: |
| 陶罐 | Rigidbody | 0.678 | 0.697 | 1.010 | 0.756 |
| 陶罐 | Physics Particles | 0.783 | 0.880 | 0.848 | 1.317 |
| 陶罐 | Hybrid | 1.008 | 0.901 | 1.998 | 1.059 |
| 玄武岩 | Rigidbody | 1.000 | 0.691 | 0.799 | 0.734 |
| 玄武岩 | Physics Particles | 0.729 | 0.872 | 0.858 | 0.911 |
| 玄武岩 | Hybrid | 0.716 | 0.854 | 0.875 | 1.004 |

使用同一份 Player 做兩組輪換，共 16,560 幀。[完整彙整 CSV](FragmentStaticPerformance.csv) 的 `first`、`repeat` 各有六列，包含預熱、首次擊破、讀回落後與完整性檢查。首組陶罐 Hybrid 三次啟動的重播整幀 p95 分別是 5.387、1.386、0.974 ms，複測合併為 1.059 ms。玄武岩原生剛體的一般幀 p95 也從 1.000 降至 0.691 ms。這些變化顯示結果受啟動與執行環境影響，無法單靠兩組數據判定原因。

對這兩個 16 片模型，建議從 **Rigidbody** 開始。它在兩組的一般幀中位數均最低，能直接參與 Unity 玩法碰撞。**Physics Particles** 的重播 CPU 呼叫 p95 較低，但整幀結果不固定，且兩組的粒子讀回落後 p95 都是 3 步。**Hybrid** 適合需要主件和細節分工的場合。選擇前應在自己的裝置、實際數量和碰撞條件下重測。

## 重現量測

1. 在獨立 Unity 專案建立 **Static Mesh Sample**。將 [FragmentStaticBenchmark.cs](../Samples~/FragmentBenchmark/FragmentStaticBenchmark.cs) 放進該專案的 Assets，讓新產生的場景排在 Build Profiles 第 0 個。選 Windows x64、IL2CPP、關閉 Development Build 與 Optimize Mesh Data，建置為 `Kiln.exe`。
2. 保留畫面渲染。在 PowerShell 進入建置目錄，使用尚未存在的輸出名稱。每輪會自行結束。

   ```powershell
   foreach ($i in 0..2) {
       .\Kiln.exe -force-d3d11 -screen-fullscreen 0 -screen-width 1152 -screen-height 720 -logFile "$PWD/case-$i.log" -fragmentStaticBenchmark "$PWD/case-$i.csv" -fragmentFirst $i | Out-Host
       if ($LASTEXITCODE -ne 0) { throw "See case-$i.log" }
   }
   ```

3. 每輪保留同名 `.log`、`.csv` 和 `.csv.proof.csv`。以 [summarize_static.py](../Samples~/FragmentBenchmark/summarize_static.py) 執行 `python -B <工具路徑>/summarize_static.py case-0.csv case-1.csv case-2.csv`。依啟動順序提供檔案，工具會檢查每輪完整性與硬體配置並輸出六列。另以不同的輸出名稱追加 `-fragmentStaticShots` 才會擷取畫面，這一輪不加入計時表。直接試玩不需命令列參數。
