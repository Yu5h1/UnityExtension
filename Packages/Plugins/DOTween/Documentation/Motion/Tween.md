# UnityExtension DOTween 的 Tween 目標 1 驗證

[Motion Tween 目標 1](../../../../../../../Motion/Documentation/ModuleSpec/Tween.md#goal)涵蓋十一個單週期純量控制情境。逐項結果見[重播清單](../../../../../checklists/item-motion-system-todo-3.checklist)，進度與依賴見 [Motion 系統卡片](http://127.0.0.1:8001/?scope=unity-extension&pin=motion-system)。

## 接入方式

```text
Motion Tween → DotNet 共用契約與 Easing → Unity Core DLL
                                          └─ DOTweenAddon → 持久 tweener
```

`com.yu5h1.dotweenextension` 1.0.0 的元件直接建立補間，Motion 套件中的 UnityTweenRunner 驅動 Core ReferenceRunner。這兩個入口都沒有實作本輪要驗證的 DOTween runner。新增的 [DOTweenRunner](../../Runtime/DOTweenRunner.cs) 放在原有的 `Yu5h1Lib.DOTweenAddon` 組件中。共用型別是 `Yu5h1Lib.Motion.Tween`。套件沿用既有的引擎外掛，專案負責提供 DLL 和 Modules。

宿主在主執行緒設定 `Tween.Default`，自行提供實作 `Tween.ISettings` 的設定和兩個時鐘的秒數。例如下列程式片段，前四行只需執行一次。

```csharp
var runner = new DOTweenRunner();
Tween.Default = runner;
var handle = Tween.Create(target, settings, 0f, 1f, apply);
handle.Play();

runner.Tick(scaledDelta, unscaledDelta);
```

每個 handle 持有一條正規化時間軸，使用 [DOTween 的個別 ManualUpdate](https://dotween.demigiant.com/documentation.php) 推進。引擎保留播放方向、位置及完成後的資源。轉接層在正向起點扣除延遲，將秒數換成單週期比例，以 Core `Easing.Evaluate` 供應曲線，再把引擎回傳的比例套到當下端點。跳至端點時直接寫入端點值，回呼可觀察到已更新的狀態。結束使用時要呼叫 `Stop` 或 `StopByTarget`。視覺組裝規範不適用於純量控制。

## 可追溯輸入

本輪固定使用 **Tween 1.0.0**。實測時 Motion 檢出 `ddc7ecf5a74660d99df09573edfb390078a762cc`，下表的規格連結指向開發目錄，原始內容以該提交與 SHA-256 為準。規格與案例均與 [DotNet 採用的來源](../../../../../../../DotNet/Documentation/Motion/Tween.md#來源與實作)相同。下表為各檔案版本及本機位元組。

| 輸入 | 版本與來源提交 | SHA-256 |
|---|---|---|
| [Tween](../../../../../../../Motion/Documentation/ModuleSpec/Tween.md) | 1.0.0 · `3b666e4` | `cdd1a382ac68b5f1aff8a34a038517213acc67cff2637de6f2d0378b4b697a85` |
| [Interpolation](../../../../../../../Motion/Documentation/ModuleSpec/Interpolation.md) | 1.1.0，沿用 1.0.0 曲線 · `63735c2` | `72807ae332829c84c80cf362639bc28771c30179d9c17633e3f89a81cbe44d79` |
| [tween_control.json](../../../../../../../Motion/tests/fixtures/tween_control.json) | schema 1 · `3b666e4` | `f9b152c14768786e165f190442f67cf499d00cb08ce184343a790b5342f87ab7` |
| [easing.json](../../../../../../../Motion/tests/fixtures/easing.json) | schema 1 · `6e355e0` | `5826bd05df45a1d83325ee6643d0b9a464e976a9896f61f32e6003fb80731e8a` |
| [manifest.json](../../../../../../../Motion/Documentation/ModuleSpec/manifest.json) | schema 1 · `d549efa`，CRLF | `1144bd67fdce12869ae8057e90a182f1d26d4084194f00e62e35c2763bee20e4` |

同一份 manifest 在 Git 中使用 LF，SHA-256 為 `915a8a50cfa47d02b02dce73c5323af6980b0d6f3bf5ed894155333e9af2a3d0`。重播先識別這兩種原始位元組，再用 manifest 逐一核對四份檔案。測試直接讀取 Motion 的檔案，沒有另存預期值。

### 實作與依賴

UnityExtension 實作與清單提交為 `b7cd5f81883d7babf5494d93973dbd2aae68a5a3`。Play Mode 在提交前以 `348f38759d65076f8f559a7363ef2802556d9827` 為基底，使用工作目錄的隔離副本。提交後從 Git 讀回下列四份檔案，與隔離宿主逐位元組比對一致。三份 C# 來源的 SHA-256 也與實載組件對應的 PDB 相符。

| 檔案 | SHA-256 |
|---|---|
| [DOTweenRunner.cs](../../Runtime/DOTweenRunner.cs) | `5cafc6aa62e5d247c240df076b305e103b06faf0f529764476e4cfc492f58b6d` |
| [TweenReplay.cs](../../Tests/Runtime/TweenReplay.cs) | `0707e85ff7f175027a2fc2a6e873a3b5d6d9bdc406ba2c9362801f4624b28b47` |
| [DOTweenRunnerTests.cs](../../Tests/Runtime/DOTweenRunnerTests.cs) | `64b9c02944813f3019b0d6b65702c371d7c6dc0675e5df3cc345a46392f15a58` |
| [測試組件](../../Tests/Runtime/Yu5h1Lib.DOTweenAddon.Tests.asmdef) | `7c4ca4786ea45d6641e97834c01f383222922ededdfc4eabe1a6d31977fed971` |

[歷史接入](../../../../../Documentation/Tween-Unity-Validation.md#core-tween-與-tweenfade)核對的是 UnityExtension `0705518`。DotNet `f93de8d` 的三個來源仍由 Unity/Core `b0bf64e` 的專案設定連結。這輪使用下列現行檔案，實載路徑及雜湊均由 Play Mode 透過組件的 `Location` 取得並與副本比對。

| 隔離宿主輸入 | 身分 | SHA-256 |
|---|---|---|
| `LocalPackages/Core/Runtime/Yu5h1Lib.Runtime.dll` | `com.yu5h1.library` 1.0.1，UnityExtension `b00291d`，assembly 1.0.0.0 | `c5ac8ca402a383daef34b19e0fee3e3980599a6c64174260ff09dd7c0cc5a891` |
| `Assets/Plugins/Demigiant/DOTween/DOTween.dll` | 1.2.765，assembly 1.0.0.0，取自獲准唯讀的既有外掛，附原 Modules | `8e90fc43ab564a5a51424af56531ab074a5a2e9cab271b2d653d287954237b83` |

## 行為映射

[行為與驗收](../../../../../../../Motion/Documentation/ModuleSpec/Tween.md#behavior-and-acceptance)的每項觀察都從公開入口取得。`ReplayMotionDelivery` 對每步記錄所有 handle 的四個狀態、寫入值和合併回呼順序。僅比對案例列出的欄位，位置與數值採原始絕對容差 `1e-6`。布林、次數和順序逐項比對，並檢查寫入先於事件。

| 行為 | 入口與重播證據 | DOTween 本輪 |
|---|---|---|
| 建立與拒絕（TWEEN-01） | `Tween.Create` · create-no-write、create-rejections，檢查拒絕診斷 | 通過 |
| 正播（TWEEN-02） | `Play` · forward-complete、play-at-end-noop、backwards-same-timeline | 通過 |
| 同軸反播（TWEEN-03） | `PlayBackwards` · backwards-same-timeline、play-at-end-noop | 通過 |
| 暫停續播（TWEEN-04） | `Pause` · pause-resume、delay-first-forward-only | 通過 |
| 時間推進（TWEEN-05） | `Tick` · forward-complete、backwards-same-timeline、invalid-dt-ignored | 通過 |
| 跳至終點（TWEEN-06） | `Complete` · complete-verb、play-at-end-noop | 通過 |
| 回起點（TWEEN-07） | `Rewind` · rewind-verb、delay-first-forward-only | 通過 |
| 停止失效（TWEEN-08） | `Stop` · stop-invalidates、下列資源檢查 | 通過 |
| 延遲（TWEEN-09） | `Tick` · delay-first-forward-only、backwards-ignores-delay | 通過 |
| 變更端點（TWEEN-10） | `From`、`To` · endpoints-change | 通過 |
| 曲線（TWEEN-11） | `Easing.Evaluate` · backwards-same-timeline、create-rejections、easing.json | 通過 |
| 目標群組（TWEEN-12） | `PauseByTarget`、`StopByTarget` · two-targets、StopFromWriterInvalidatesGroupBeforeEvents | 通過 |
| 注入（TWEEN-13） | `Tween.Default`、`Tween.Create` · 所有案例及拒絕診斷 | 通過 |
| 多週期（TWEEN-14） | SelectClockAndIsolateRunners 確認拒絕多週期 | 拒絕通過，循環未驗 |
| 時鐘（TWEEN-15） | SelectClockAndIsolateRunners 分開傳入兩個時間差 | 顯式選鐘通過，實際 Unity 時鐘未驗 |
| 宿主生命週期（TWEEN-P1） | 實際元件停用、銷毀與 Unity 時鐘接線 | 未跑，屬元件接入 |
| 資源與回呼（TWEEN-P2） | PersistentTimelineAndRecycledCallbacks、ExternalKillReleasesHandle、StopFromWriterInvalidatesGroupBeforeEvents | 通過 |

資源檢查以 `DOTween.TweensByTarget` 觀察實體。每個擁有者在同一 handle 上兩次反播、完成及反向返回，停止後兩輪操作都必須無效。第二個擁有者必須重用同一個引擎物件，且前一個擁有者不得再收到寫入或事件。另檢查外部 Kill 與寫入時停止整組。

## 命令與證據

2027-01-02，Windows x64。以下路徑相對於工作區根目錄。本機隔離輸出位於 `bin/Validation/DOTweenReplay/Release`。

- .NET SDK 10.0.401 的 Roslyn 使用 C# 9、`-nostdlib+ -target:library -parallel-` 和已安裝的 Unity 參考組件。新增 runtime 與測試來源在 6000.3.9f1、6000.7.1f1 都可編譯。6000.7.1f1 另以 `Compile/*.rsp` 編譯 Modules、Runtime、Editor 和 Tests，引用本機 Yu5h1LibTest 的 UI 和 Common 組件。原有 `TweenBehaviour.cs:115` 報 CS0649。此編譯步驟未啟動 Unity。
- `dotnet bin/Validation/DOTweenReplay/Release/Compile/AdapterCheck.dll` 在 .NET 10.0.12 載入上表的 Core DLL，用 ReferenceRunner 校驗重播工具。結果在 `Compile/CoreAdapterCheck.txt`，14 案例 123 步、44 筆曲線、6 筆拒絕及 36 筆經 runner 的取樣通過。這次執行只證明 Core 路徑和比對工具，DOTween 另計。

### Unity Play Mode

隔離宿主 `Host` 使用 6000.7.1f1。Core、common 1.0.0 和 DOTween 擴充套件都由 `file:../LocalPackages` 下的獨立副本載入。Unity 內附 uGUI 2.7.0、Test Framework 1.9.0。只有 DOTween 擴充套件加入 testables，沒有改用戶專案的 manifest 或場景。測試在隔離宿主設定 `Tween.Default`，若原先已有 runner 會於結束時還原。

#### 選取本輪的 Motion 輸入

實測時 `YU5H1_MOTION_ROOT` 指向當時的 Motion 工作目錄。重播時從 UnityExtension 根目錄執行下列 PowerShell，將同一提交的五份檔案匯出到新目錄，無須切換 Motion 分支。`-c core.autocrlf=false` 只對這次匯出生效，避免 Git 將 `Tween.md`、`tween_control.json` 和 `easing.json` 的 LF 轉為 CRLF，導致 SHA-256 與 manifest 不符。

```powershell
$revision = 'ddc7ecf5a74660d99df09573edfb390078a762cc'
$source = Join-Path ([IO.Path]::GetTempPath()) ("Tween-1.0.0-" + [guid]::NewGuid().ToString("N"))
$inputs = @(
    'Documentation/ModuleSpec/manifest.json'
    'Documentation/ModuleSpec/Tween.md'
    'Documentation/ModuleSpec/Interpolation.md'
    'tests/fixtures/tween_control.json'
    'tests/fixtures/easing.json'
)
git -C ../../Motion -c core.autocrlf=false archive --format=zip "--output=$source.zip" $revision -- @inputs
if ($LASTEXITCODE) { throw 'Motion snapshot export failed' }
Expand-Archive -LiteralPath "$source.zip" -DestinationPath $source -ErrorAction Stop
$env:YU5H1_MOTION_ROOT = $source
```

確認匯出的 manifest 符合[可追溯輸入](#可追溯輸入)所列的 LF 版 SHA-256（`915a8a50…`），再依 manifest 的 `files` 核對兩份規格和兩份案例。若雜湊不符，先檢查匯出指令的換行選項和來源提交，保留測試的版本、雜湊、預期值和容差。

#### 在隔離宿主重播

取得啟動授權後，在同一個 PowerShell 工作階段從 UnityExtension 根目錄執行。測試組件只在 Editor 的 Play Mode 執行。批次工具將日誌及測試 XML 放在 `Host-Build/logs`，逐步觀察放在 `Host/Logs/DOTweenReplay-*.txt`。

```powershell
(Get-Process -Id $PID).PriorityClass = 'BelowNormal'
$project = (Resolve-Path ../../bin/Validation/DOTweenReplay/Release/Host).Path
python -B Tools/agent/unity_batch.py $project --timeout 240 -- -nographics -job-worker-count 4 -runTests -testPlatform PlayMode -assemblyNames Yu5h1Lib.DOTweenAddon.Tests
```

### 2027-01-02 執行結果

Unity `6000.7.1f1 (d6f3d73be958)`，WindowsEditor PlayMode。啟動一次，26 秒退出，exit 0。測試 5/5 通過，編譯錯誤 0。Common 的產生檔 `__Yu5h1Lib__Common__SFR.generated.cs` 有 CS0436，`WindowAspectRatioController.cs` 有 CS0414。實際套件解析為 3 個本機副本、50 個 Unity 內附套件。

- 14 案例、123 步通過，9 次拒絕分別回報 Duration、Delay、curveId 或 from。從逐步紀錄再對照原始 JSON，74 個位置的最大絕對誤差約 `2.38419e-8`，88 組寫入清單共 40 個值，最大誤差約 `4.76837e-8`。59 個播放狀態、19 個有效狀態、9 個方向及 92 組事件清單一致。紀錄保留含未指定欄位的完整觀察。
- [曲線範圍、取值、端點與拒絕（EASE-01～04）](../../../../../../../Motion/Documentation/ModuleSpec/Interpolation.md#behavior-and-acceptance)由本次載入的 Core 驗證 44 筆取樣和 6 筆拒絕。另經 DOTween 公開入口比對區間內全部 36 筆取樣。
- 同一 tweener 在完成及反播後維持有效。停用舊 handle 後，測試以物件身分確認新擁有者取得同一資源，前一個擁有者的紀錄保持空白。外部釋放、回呼中停止群組、兩個 runner 共用目標與顯式選鐘均通過。

| 本機證據，相對於 `bin/Validation/DOTweenReplay/Release` | SHA-256 |
|---|---|
| `Host/Logs/DOTweenReplay-20270101-163816.txt`（檔名為 UTC） | `9fa909a011c653307c154a4dfa94ba48f10ad61e0a7d59892cdde76c3cd82f34` |
| `Host-Build/logs/20270102-003754-tests.xml` | `1a0979a49ae9ad676e8956795a9f31bd71341c82494665eac4f62fddcefc4fd2` |
| `Host-Build/logs/20270102-003754-tests.log` | `01b59f9b42b4f4d0c733c9f9f5e11ecc5d735c0dceb970888c17883007cd19e4` |
| `Host/Library/ScriptAssemblies/Yu5h1Lib.DOTweenAddon.dll` | `cd2066a040795492a44dc46f8eeae4100a53f5492e3e2022a15712c32c864989` |
| `Host/Library/ScriptAssemblies/Yu5h1Lib.DOTweenAddon.Tests.dll` | `183053ea2e1bf22138059aa54f29bd7085398a25569882ab5303cc87748836d0` |

## 輪次與結論

| 規格 | 來源 | 實作 | 清單 | 執行範圍 |
|---|---|---|---|---|
| Tween 1.0.0 | 規格 `3b666e4`，輸入 `ddc7ecf` | `b7cd5f8` | `b7cd5f8`，沿用 `cecf241` 的原條件 | WindowsEditor 純量單週期 11/11 情境與資源回呼 |

上述宿主通過目標 1 的共用案例及持久資源檢查。本輪未在提交後的乾淨檢出重跑 Unity。非純量、多週期、元件遷移、PrimeTween、Player 與實機皆未驗。雙 runner 結論由 Motion 依兩端證據核對。
