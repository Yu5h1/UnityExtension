# 碎片表演

在 Unity 6000.6 中，由 `FragmentEffect` 接收命中、借出整組並發送事件。物件能否被破壞、何時隱藏與重生，仍由遊戲決定。首版使用預切分片，沒有執行期切割。

## 試玩木箱

1. 儲存目前場景 → **Tools → Yu5h1Lib → Fragments → Create Crate Sample**。工具在 Assets 建立新的範例資料夾並開啟場景。
2. 選擇 **Cedar crate** → **Preview → Assembled** → 點擊木箱左上角 → **Play** → **Restore**。預覽只在獨立副本上計算初速、自旋及重力。
3. 進入 Unity Play Mode → **Tap 4**。傷害低於 8，木箱仍有 40 HP。
4. **Hit 40** → 等 14 塊木板落地 → **Push** → **Reset**。木板受第二次推力，重設後回收，完整木箱恢復。
5. **Replay Arc** → **Replay 3D**。兩次使用同一份網格。程序動畫無碰撞並自動退場，3D 剛體可持續互動至重設。
6. 在上排切換 **Rigidbody**、**Physics Particles**、**Hybrid** 和 **CHIPS** 數量，再按 **Replay**。切換選項會先重設。**Replay 3D** 和 **Replay Arc** 都回到零碎屑。舊範例需重建才有碎屑模板與粒子場地。

## 木箱的三種運動配置

| 模式 | 14 片主要木板 | 0、32、128 或 512 片木屑 | 互動範圍 |
| --- | --- | --- | --- |
| Rigidbody（預設） | Rigidbody | Rigidbody | Unity 3D 物理接觸、堆疊及碰撞事件 |
| Physics Particles | Motion 四點剛體群 | Motion 四點剛體群 | 同一個粒子世界與地板代理。大木板的邊和中心可能穿過其他物件，僅作試驗 |
| Hybrid | Rigidbody | Motion 四點剛體群 | 木板和木屑各自接觸地面，兩個世界彼此沒有碰撞或力的交換 |

每個木箱由兩個 `FragmentEffect` 共用完整外觀。主板和木屑各自保留一組，套用同一命中、種子與方向。零片時停用木屑入口。呼叫 `Select(mode, count)` → `PrepareComparison()` → `Strike()` → `Push()` → `ResetCrate()`。木屑會先試播，主板遭拒時木屑也會取消。遊戲判定請訂閱木箱的 `Broken`，個別表演的 `OnPlay` 只代表該組開始。量測條件與結果見[木箱效能實測](FragmentCratePerformance.md)。

### 設定 Physics Particles

1. 每片使用 MeshRenderer、MeshFilter、動態 Rigidbody 和一個置中的實心 BoxCollider。來源及片件用單位縮放。厚度必須小於另外兩邊，避免四點退化。由已烘焙的盒子取寬面四角內縮半厚度，粒子半徑為厚度的一半，每點分得四分之一質量。取樣在建立池時完成。
2. 場景新增獨立的 **Fragment Particle World**，指定啟用中的方盒地板與容量，或呼叫 `Configure(capacity, floor)`。地板代理建立後跟隨 Transform，保留建立時的 BoxCollider 中心和尺寸。開啟 **Interpolate Colliders** 可在子步間插值連續移動的板，沒有完整 CCD。木箱使用靜態地板、8 子步、無實體連接段。
3. 在 **Fragment Effect → Motion** 選 **Physics Particles** → 指派 **Particle World**。場地須和表演在同一場景，播放期間保持啟用。所有載入場景的其他粒子來源、發射器、碰撞體、目標及體積都要明確指定自己的 ParticleWorld，包含稍後動態加入的元件。首次準備會拒絕現有的隱式綁定。裝置須支援 Compute Shader 和非同步讀回，準備失敗時查 `LastError`。
4. 容量按保留中的片數計算。範例容量 700，三組木屑模板和主要木板全預熱共占 686 個群，最多同時播放 526 片。每個群保留四個粒子。回收會停放，丟棄群或卸載才釋放。重播會重置姿勢和速度，仍有求解器的暫存配置。

粒子世界使用一次批次讀回更新本步的活動 Mesh 姿勢，每片 32 B，同時最多三筆未完成的要求。舊代次和過期的步數不會覆蓋新一輪姿勢。顯示可能落後物理數步，極短播放可能在首次讀回前就被取消。需要精確接觸、阻擋、傷害、站立或雙向推動時使用原生剛體。KFC 石門和平台維持 Rigidbody2D。

## 製作預切組

1. 在完整外觀上加入 **Fragment Effect**。拖入帶有 MeshFilter 的 MeshRenderer，或裝好 2D 套件後拖入 SpriteRenderer。若拖入整個物件，只有唯一有效候選會自動填入。
2. 多物件可選取後執行 **Tools → Yu5h1Lib → Fragments → Bind Selected Sources** → 檢查清單 → 套用。已指定的引用保持原樣，可用 Undo 還原。
3. 將預切 Prefab 拖入 **Pieces Root**。根節點作為來源的局部座標原點，每個直接子物件代表一片。保留各片局部姿勢，避免巢狀分片。圖形可用 MeshRenderer 加 MeshFilter 或 SpriteRenderer，指定有效材質。
4. 需要接觸時，每片使用同一種動態剛體和相對應的實心碰撞體。3D 用基本形狀或凸 MeshCollider，先把負尺度、不等比縮放及剪切烘進幾何。2D 來源可搭配網格外觀和 Rigidbody2D。只需程序動畫時可省略剛體。需要透明退場時使用支援透明度的材質。
5. **Bake…** → 在 Assets 內選擇輸出位置 → **Check**。保留原始預切組，播放使用產出的 FragmentData 與 Prefab。輸入變更後用 **Rebuild…**。支援多個來源共用同一份資料，來源圖形、Sprite 繪製模式及非 Simple 尺寸須相符。
6. 選擇 **Motion** → 設定方向、速度、自旋與種子 → 設定 **Lifetime** 及 **Pool**。切換到相容運動無須重新烘焙。若要清除，先用 **Clear…** 檢視受影響的引用，確認不再使用生成資料後才繼續。清除會移除生成的 Prefab 及所屬子資產，保留資料容器與手工分片。

## 接入遊戲

由持有者保留本次 `FragmentPlayback`。下例的 `effect` 是目標上已配置的元件，`target` 是擊破時要停用的完整物件。

```csharp
var hit = new FragmentHit(point, normal, strength);
if (effect.TryPlay(hit, out var playback, () => target.SetActive(false)))
    current = playback;
else
    Debug.LogWarning(effect.LastError, target);
```

- 掛上事件後呼叫 `Prepare()` 或讓元件在 Start 預熱。`OnPrepared` 每次成功綁定通知一次。停用或 `Release()` 會解除綁定，已飛出的整組繼續播放。
- `TryPlay` 先檢查、借用與取樣，再同步執行呼叫端的動作。這個動作應一次完成，不可丟出例外或卸載場景。啟動後 `OnPlay` 傳出識別。一般 UnityEvent 可直接接 `Play()`，隱藏目標時仍須自行安排遊戲邏輯。
- 速度用 m/s，Inspector 自旋用度/秒，`FragmentHit.angularVelocity` 用弧度/秒。`strength` 是額外飛散量的倍率。初速會加上來源線速度與繞 `center` 的點速度。2D 只採用平面速度及 Z 軸自旋。
- `Duration` 含最後 `Fade` 秒，曲線由 0 到 1 表示透明度增加。世界表演跟隨遊戲時間。自然結束先通知 `OnComplete`，清理後再通知 `OnRecycled`。勾選 `Hold` 時由場地重設呼叫 `current.Cancel()`。取消和卸載只通知回收，過期識別再次取消無效。
- 同一場景按資料、版本和運動分池。粒子模式也依所選場地分池。共用時建議使用一致的池設定。預熱不得超過保留量或同時使用上限。共用池採用要求過的最大保留量。每次借用以呼叫者的 Capacity 檢查該池活動組數，以 Body Budget 檢查場景活動剛體總數。滿載會拒絕整次破壞，原物件由呼叫端保留。每個元件同時只播一組。
- 請把借出的 Root 視為暫用。`current.Push(velocityChange)` 對這一輪的 3D 剛體或粒子群施加世界座標速度變化，回傳受影響的片數。避免改寫階層、共享網格或材質。更新接線前先確認失敗時不會停用來源。Skin 和 UI 碎片未接入此版本。
