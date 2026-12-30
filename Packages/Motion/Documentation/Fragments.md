# 碎片表演

在 Unity 6000.6 中，一個 `FragmentEffect` 接收一次命中，共用同一個來源，管理一組或多組預切碎片。每組可選不同運動方式，整場共用事件與播放識別。遊戲決定物件能否被破壞、何時隱藏與重生。執行期不切割幾何。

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

新木箱場景只有一個 `FragmentEffect`。主組是木板，Group 1 是木屑，零片時停用 Group 1。兩組共用命中、種子與方向。量測時啟用的組都必選，任何一組借不到，木箱保留外觀、碰撞和血量。遊戲判定請訂閱木箱的 `Broken`，整場開始時只收到一次 `OnPlay`。

程式流程為 `Select(mode, count)` → `PrepareComparison()` → `Strike()` → `Push()` → `ResetCrate()`。舊版帶有三套木屑的範例會在 Awake 沿用原模板，保留原場景與停用的子物件。只含 14 片木板的舊範例可繼續單組播放。舊的量測程式仍可讀取木屑根節點及池數量。自訂程式若依賴舊版型別或單獨取消木屑，請改用下方整場 API。量測條件與結果見[木箱效能實測](FragmentCratePerformance.md)。

### 設定 Physics Particles

1. 每片使用 MeshRenderer、MeshFilter、動態 Rigidbody 和一個置中的實心 BoxCollider。來源及片件用單位縮放。厚度必須小於另外兩邊，避免四點退化。由已烘焙的盒子取寬面四角內縮半厚度，粒子半徑為厚度的一半，每點分得四分之一質量。取樣在建立池時完成。
2. 場景新增獨立的 **Fragment Particle World**，指定啟用的方盒地板與容量。地板代理跟隨 Transform，保留建立時的 BoxCollider 中心和尺寸。新建木箱範例使用 8 子步，不啟用實體連接段。舊場景要重現本輪設定，請在第一次準備前，於 **Fragment particle world** 套用以下設定，或呼叫 `Configure(capacity, floor, interpolateColliders: true, stabilizeRigidContacts: true, sweepPlateContacts: true, damping: 0.35f, settleOnStaticPlates: true)` 並確認傳回 `true`。
   - **Interpolate Colliders** 在子步間更新移動板的位置與旋轉。
   - **Stabilize Rigid Contacts**（P2）在形狀匹配後修正殘餘接觸與向內速度。
   - **Sweep Plate Contacts**（P3）檢查高速相對移動是否穿過有限板面。地板的局部 Y 軸須為最薄方向。地板重借或瞬移時，先把 Rigidbody 與 Transform 同步至新姿勢，再呼叫 `MarkFloorTeleported()`，避免重設路徑產生碰撞。
   - **Settle On Static Plates** 配合 P2，讓靜止地板的淺接觸保留摩擦與旋轉。判定範圍見[靜止板接觸](ParticlePhysics/ParticleSolver.md#靜止板接觸)。
   - **Damping** 設為 `0.35`。這是木箱粒子的全程速度衰減，會改變飛行距離。舊場景沿用零阻尼。

   設定套用到共用此場地的粒子群組。純 Rigidbody 和零木屑 Hybrid 在新場景不需要初始化 GPU。舊資料與原本的兩個或三個參數 `Configure` 呼叫預設關閉 P2、P3。多板夾擊與任意網格未提供完整連續碰撞保證。
3. 在 **Fragment Effect → Motion** 選 **Physics Particles** → 指派 **Particle World**。場地須和表演在同一場景，播放期間保持啟用。所有載入場景的其他粒子來源、發射器、碰撞體、目標及體積都要明確指定自己的 ParticleWorld，包含稍後動態加入的元件。首次準備會拒絕現有的隱式綁定。裝置須支援 Compute Shader 和非同步讀回，準備失敗時查 `LastError`。
4. 容量按保留中的片數計算。範例容量 700，三組木屑模板和主要木板全預熱共占 686 個群，最多同時播放 526 片。每個群保留四個粒子。回收會停放，丟棄群或卸載才釋放。重播會重置姿勢和速度，仍有求解器的暫存配置。

粒子世界使用一次批次讀回更新本步的活動 Mesh 姿勢，每片 32 B，同時最多三筆未完成的要求。舊代次和過期的步數不會覆蓋新一輪姿勢。顯示可能落後物理數步，極短播放可能在首次讀回前就被取消。需要精確接觸、阻擋、傷害、站立或雙向推動時使用原生剛體。KFC 石門和平台維持 Rigidbody2D。

## 自動切割封閉模型

**[比較 Parallel 與 Voronoi](FragmentVoronoi.md)**　Kiln 和 Vector 在 Play Mode 可切換兩套預切資料。舊場景可照常播放。要試兩種切法，請從選單另建範例。

**[依撞擊位置改變碎片大小](FragmentImpact.md)**　在完整模型上點滑鼠左鍵，選擇最近的預切區域。Kiln 和 Vector 共用密度設定、預覽及兩組池化流程。

**[陶罐與玄武岩範例](FragmentStaticPerformance.md)**　儲存場景 → **Tools → Yu5h1Lib → Fragments → Create Static Mesh Sample** → **Play**。切換 **Vessel** 和 **Basalt**，按 **Break** 檢查切面。動畫角色則看 [Vector](FragmentCutPerformance.md)。

| 來源 | 指定方式 | 擊破時 |
| --- | --- | --- |
| 靜態 MeshRenderer | 同物件的 MeshFilter 指定已儲存的 Mesh | 直接使用預切網格，不做蒙皮取樣 |
| SkinnedMeshRenderer | 指定有骨骼權重或 Blend Shapes 的 Mesh | 共用一次姿勢取樣並重建每片外表與封口 |

1. 退出 Play Mode，在完整外觀加入 **Fragment Effect** → **Source** 指定上表的 Renderer。啟用來源網格的 **Read/Write**，每個三角形 submesh 各指定一個已儲存的外表材質。先把負尺度、不等比縮放及剪切烘進幾何。
2. 展開 **Cut by Geometry**，在 **Method** 選 **Parallel**（平行剖切，舊設定的預設值）或 **Voronoi**（立體不規則碎裂）。設定 **Target Pieces**（初始 24）及獨立的 **Interior Material**。Voronoi 的 **Cut Seed** 只控制形狀。按 **Preview Cut**，拖曳 **Separation** 和 **Rotation** 先看原始網格的切口與實際片數。這一步只建立暫存網格。
3. 按 **Cut and Bake Two Groups**。如已有配置，確認後只替換元件上的群組與必要的物理預算。生成器把網格、預切 prefab 和烘焙資料存進 Assets 下新建的 `Mesh fragments` 或 `Skin fragments` 資料夾，保留舊資產、來源、事件與粒子世界。取消或切割失敗會保留原接線。
4. 檢查 **Primary group** 和附加組。Parallel 依局部包圍盒體積排序，Voronoi 依封閉幾何的體積排序，較大的一半在主組，兩組預設都用 **Physics 3D**。要做 Hybrid，在附加組選 **Physics Particles** 並指定同場景的 **Particle World**。要用全粒子，兩組都切換並指定同一個世界，確認容量足夠。
5. **Preview → Assembled** 比對外表。再進入 Play Mode 檢查內面、接縫與回收。動畫角色要等姿勢更新後才命中。自訂物件需由遊戲觸發播放及隱藏來源，範例的按鈕只屬於展示場景。

自動切割先按位置配對每條邊，分離封閉體。每個閉體起算一片，Parallel 沿原始最長軸切割。Voronoi 依閉體體積分配種子，取相鄰種子的垂直平分面切開，單一閉體上限為 128 個種子。一次切割可能產生多個獨立區塊，實際數量可能多於目標。原本獨立的小物件可以沒有切面。最後一個材質槽留給封口，未切到時保持空槽。調整參數後須再次烘焙才會替換群組。編輯來源網格或需要更換切面材質時請重新切割。

使用前先修正開口、反向、非流形或重合的面。焊接處位置須相同，蒙皮模型另要求骨骼權重與 Blend Shape 位移一致。無法安全封口的巢狀洞或交叉輪廓會拒絕切割。保留外表材質、法線、切線、頂點色及 2 至 4 分量的 UV。靜態網格保留 UV0～7，蒙皮網格保留 UV0～5，需空出 UV6、UV7 保存來源對應。新增外表頂點的 UV 採插值，沒有重新展開光照貼圖。每片用單一置中盒近似碰撞範圍。

新切出的靜態碎片預設使用 **Continuous Speculative**，減少薄片快速旋轉、移動時穿過地板的風險。切換為粒子運動時由粒子世界處理碰撞。這項預設只用在新生成的靜態模板。既有資產、手動預切和蒙皮的剛體設定會保留。

## 製作預切組

1. 在完整外觀上加入 **Fragment Effect**。拖入帶有 MeshFilter 的 MeshRenderer，或裝好 2D 套件後拖入 SpriteRenderer。若拖入整個物件，只有唯一有效候選會自動填入。
2. 多物件可選取後執行 **Tools → Yu5h1Lib → Fragments → Bind Selected Sources** → 檢查清單 → 套用。已指定的引用保持原樣，可用 Undo 還原。
3. 將預切 Prefab 拖入 **Pieces Root**。根節點作為來源的局部座標原點，每個直接子物件代表一片。保留各片局部姿勢，避免巢狀分片。圖形可用 MeshRenderer 加 MeshFilter 或 SpriteRenderer，指定有效材質。
4. 需要接觸時，每片使用同一種動態剛體和相對應的實心碰撞體。3D 用基本形狀或凸 MeshCollider，先把負尺度、不等比縮放及剪切烘進幾何。2D 來源可搭配網格外觀和 Rigidbody2D。只需程序動畫時可省略剛體。需要透明退場時使用支援透明度的材質。
5. **Bake…** → 在 Assets 內選擇輸出位置 → **Check**。保留原始預切組，播放使用產出的 FragmentData 與 Prefab。輸入變更後用 **Rebuild…**。支援多個來源共用同一份資料，來源圖形、Sprite 繪製模式及非 Simple 尺寸須相符。
6. 選擇 **Motion** → 設定方向、速度、自旋與種子 → 設定 **Lifetime** 及 **Pool**。切換到相容運動無須重新烘焙。若要清除，先用 **Clear…** 檢視受影響的引用，確認不再使用生成資料後才繼續。清除會移除生成的 Prefab 及所屬子資產，保留資料容器與手工分片。

## 蒙皮模型

**[Vector 多骨角色與切面驗收](FragmentCutPerformance.md)** 使用幾何切割。**Tools → Yu5h1Lib → Fragments → Create Weighted Character Sample** → **Play**。按 **Break** 檢查橘色切面。原有 Relay 展示逐骨拆分，兩個場景共用動畫取樣、物理群組與回收流程。

先試玩 [Relay 角色與三模式驗收](FragmentSkinPerformance.md)。儲存目前場景 → **Tools → Yu5h1Lib → Fragments → Create Skinned Character Sample** → **Play**。角色以 Hybrid 跑步。**Strike** 切換到出拳動畫，**Break** 才會打散角色。選 **18%** 或 **68%** 可以固定擊破姿勢，**Replay** 會重用同一個姿勢。切換模式後再選一次相同百分比，方便比較。

### 製作自己的角色

可讀且封閉的網格可以使用[自動切割封閉模型](#自動切割封閉模型)。若要自行指定每個破口的位置，請使用下面的手動流程。

#### 手動提供預切組

1. 在 **Source** 指定 SkinnedMeshRenderer。來源要有骨權重或 Blend Shapes，烘焙時使用可讀的三角網格。要用骨骼動畫的當前姿勢，請讓動畫先更新。
2. 依未變形的網格製作 **Pieces Root**。每片是直接子物件，使用可讀的 MeshFilter 與 MeshRenderer，保留材質和 UV。切點須在原三角面上。各組分配不同三角面，避免重複。先把鏡射和非單位縮放烘進幾何。
3. 每組選一種模板。純 **Procedural** 可只用網格。要切換物理，組內每片都要有可定義方向的三個非共線頂點、動態 Rigidbody 和單一置中的實心 BoxCollider。把樞紐放在片的局部包圍盒中心。四點粒子還需要盒子的厚度小於另外兩邊，並指定同場景的 **Particle World**。
4. 逐組 **Bake…**，選擇 **Motion** → **Preview → Assembled**。檢查接縫，改變骨骼姿勢後再次按 **Assembled**。原始模型、碰撞盒或切片改動後，以 **Rebuild…** 更新。舊版純網格資料可繼續播程序動畫，需要物理時再補齊代理並重烘。
5. 在 Play Mode 切換兩種姿勢，分別命中。每次命中只取樣一次，同一場各組沿用這次的姿勢。兩個實例可以共用資料，各自更新借出的網格。需要隱藏角色時，在 `TryPlay` 的提交動作中停用來源。

新切點使用原三角形的重心座標插值。手動預切若完全重疊且位置、UV、法線都相同，可能對到不同骨權重，請分開這些面。擊破後各片保持當下形狀，脫離骨骼。Rigidbody 依當前姿勢調整盒子方向和大小。Physics Particles 在每軸尺寸變化 5% 加浮點誤差內重用四點配置。自動切割會啟用 `fitParticleProxy`，超出時在啟動前重配。舊版固定配置若超限，請拆小或改用 Rigidbody。必選組失敗時會回收已借出的片並保留角色，原因見 `LastError`。

## UI 圖像

| 來源 | 套件 | 條件 |
| --- | --- | --- |
| Image | UI | Canvas 下的 Simple Image，關閉 Use Sprite Mesh。支援保持長寬比，不支援圖集旋轉與分離 Alpha |
| RawImage | UI | 指定 Texture，沿用 UV Rect，包括反向 UV |
| UIDocument | UIToolkit | 在 **Element Name** 填入 UXML 或執行期建立的唯一元素名稱。目標為單張 Image 或有背景圖的葉節點 |

1. 指定 **Source**，或執行 **Bind Selected Sources**。同一物件上有多個候選時，手動指定要使用的元件。
2. 設定 **Grid** 的欄數與列數 → **Bake Grid…** → 儲存為新的 FragmentData。先用 4 × 3 試作。最多 1,024 格，此上限只限制輸入。調整格數後用 **Rebuild Grid…**，其他引用同份資料的組也會更新。
3. 同一份正規化格線可套用到三種來源，繪製層依 Adapter 分池。**Motion** 選 **Procedural**。速度以每秒移動的版面單位數計算，可先試 150。**Unscaled UI** 預設開啟，暫停遊戲時仍可播放。
4. 等圖像顯示且版面尺寸有效，再呼叫 **Play**。預設從中心命中。程式傳入的 `FragmentHit.point` 使用正規化座標，左下角是 (0, 0)，右上角是 (1, 1)。圖像、色彩、尺寸和 UV 在播放前重新取得。Inspector 顯示格線，動態影像與遮罩在 Play Mode 核對。
5. 要隱藏原圖，在提交動作中關閉 Image 或 RawImage 的 `enabled`，或將目標元素設為 `DisplayStyle.None`。保留宿主、目標節點與父層。宿主若在提交時移除，播放會失敗，提交動作的外部變更須由呼叫端處理。播放中失去宿主會取消並回收。重新打開文件後，先恢復圖像並等新版面就緒。

碎片不攔截指標事件。Canvas 使用相鄰同層容器，沿用祖先遮罩與排序，不複製來源自己的遮罩、CanvasGroup、自訂幾何或網格效果。UI Toolkit 只取單圖，未擷取文字、邊框和整棵子樹。UI 的 `Root` 供播放狀態追蹤，原生 UI 圖層由各自的套件管理。

UI Toolkit 的 Image 貼圖會在旋轉前裁切幾何與 UV。背景圖、Sprite 與向量圖使用形狀遮罩，繪製目標須有可用的 stencil 緩衝區。已在 Windows D3D11 測試這四種來源。自訂 RenderTexture 或其他裝置應先檢查旋轉後的角落是否露出相鄰格。

## 單一元件管理多組碎片

1. 先完成主組的預切與設定。原本的 Data、Motion、Pool 和事件欄位沿用，既有場景無須重存。主組固定啟用且必選。
2. 於 **Fragment Effect → Add Group** 建立額外組。填寫 **Name**、**Pieces Root**，分別烘焙所需的資料，或指定已烘焙的 **Data**。所有組必須符合相同來源。**Remove Group** 只移除元件上的設定。刪除生成資產前，用 **Clear…** 檢視引用，停用組也列入。
3. 每組各選 **Motion**。例如主組選 **Physics 3D**，木屑選 **Physics Particles** 並指派 **Particle World**，煙塵模型可用 **Procedural**。各組分別設定 **Prewarm**、**Retained** 和 **Capacity**。共用的 **Body Budget** 限制場景中活動的物理碎片總數，程序動畫不占用。
4. 不勾選 **Override Launch** 時，額外組沿用主組的速度、自旋、方向與種子。勾選 **Override Lifetime** 可讓木屑提早退場，同時保留持續互動的木板。用 **Preview** 看各組的軌跡與退場時間，接觸、淡出與實際 GPU 讀回請在 Play Mode 檢查。
5. **Enabled** 關閉時完全略過該組。勾選 **Optional** 後，只在池、場景剛體預算或粒子空間不足時省略此組。配置錯誤、缺少場地、裝置不支援或已過期的 Editor 配方仍會阻止整場播放。先處理必選組，再依欄位順序借用選填組。

主組編號為 0，`AdditionalGroups[0]` 對應 `playback.GetGroup(1)`。編號保留到這次播放結束，停用、省略或已退場的組會傳回無效檢視。編輯陣列時，請留意移除組別會改變後方索引。每次播放只取樣一次來源與命中，已飛出的碎片不隨設定變更而重新分組。

## 接入遊戲

由持有者保留本次 `FragmentPlayback`。下例的 `effect` 是目標上已配置的元件，`target` 是擊破時要停用的完整物件。

```csharp
var hit = new FragmentHit(point, normal, strength);
if (effect.TryPlay(hit, out var playback, () => target.SetActive(false)))
    current = playback;
else
    Debug.LogWarning(effect.LastError, target);
```

- 掛上事件後呼叫 `Prepare()` 或讓元件在 Start 預熱。`OnPrepared` 每次成功綁定通知一次。請在準備前完成群組配置。若監聽器改變綁定，本次拒絕播放。停用或 `Release()` 會解除綁定，已飛出的各組繼續播放。
- `TryPlay` 先檢查、借用與取樣，再同步執行呼叫端的動作。這個動作應一次完成，不可丟出例外或卸載場景。啟動後 `OnPlay` 傳出識別。一般 UnityEvent 可直接接 `Play()`，隱藏目標時仍須自行安排遊戲邏輯。
- 速度用 m/s，Inspector 自旋用度/秒，`FragmentHit.angularVelocity` 用弧度/秒。`strength` 是額外飛散量的倍率。初速會加上來源線速度與繞 `center` 的點速度。2D 只採用平面速度及 Z 軸自旋。
- `Duration` 含最後 `Fade` 秒，曲線由 0 到 1 表示透明度增加。各組依遊戲時間獨立退場，最後一組自然結束時才通知一次 `OnComplete`，清理後再通知一次 `OnRecycled`。有任何組勾選 `Hold` 時，重設請呼叫 `current.Cancel()`。取消、組件損壞或卸載只通知回收。過期識別不能取消或推動下一次播放。
- 同一場景按資料、版本、運動方式和組別編號分池。粒子模式也依場地與是否選填分池。共用時建議採一致設定，保留量取要求過的最大值，預熱不得超過保留量或同時使用上限。必選組需要空間時，可釋出同場地的閒置選填粒子。切換配方、停用群組與解除綁定都可能留下已預熱的必選池，請為所有保留中的模板配置足夠粒子容量。
- 每個元件同時只播一場。`current.Root`、`effect.ActiveCount` 和 `effect.AvailableCount` 保留主組語意。主組退場後，`Root` 可能已空，請依 `current.IsActive` 判斷整場是否仍在播放。`ActiveGroupCount` 和 `PieceCount` 合計仍在場的組數和片數。`GetGroup(i)` 讀取當次組別，`GetActiveCount(i)`、`GetAvailableCount(i)` 查目前綁定的共用池。`LastSkippedGroupCount` 顯示成功開播時因容量省略的組數。
- 請把借出的 Root 視為暫用。`current.Push(velocityChange)` 對這一輪的 3D 剛體或粒子群施加世界座標速度變化，回傳受影響的片數。避免改寫階層、共享網格或材質。更新接線前先確認失敗時不會停用來源。

需要判斷旋轉板、重塊或細長條的接觸可靠性時，請先看[混合碎片群接觸實測](FragmentMixedContacts.md)。正式的 Physics Particles 仍使用每片四點的盒形模板。
