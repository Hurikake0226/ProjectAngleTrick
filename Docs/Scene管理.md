# Scene管理

`設計.md`と`ルール`配下の規約に基づく、起動からステージを開始するまでの構成です。

| シーン | パス | 役割 |
| --- | --- | --- |
| AppScene | `Assets/_Projects/Scenes/AppScene.unity` | ビルドの起動点。共有Scopeとフェードを常駐させる |
| TitleScene | `Assets/_Projects/Scenes/TitleScene.unity` | ステージ選択画面への入口 |
| StageSelectScene | `Assets/_Projects/Scenes/StageSelectScene.unity` | ステージ選択、記録表示、コントローラー設定 |
| Stage 01 | `Assets/_Nimi/test_nimi.unity` | 検証用のゲーム本体 |
| Stage 01 UI | `Assets/_Nimi/test_gameui.unity` | ゲーム中のUIとコントローラー設定 |

## 起動と常駐

1. ビルドの起動シーンは `AppScene` です。VContainerの `AppStartup` が `TitleScene` を開きます。
2. タイトルの「ステージセレクト」で `StageSelectScene` を開きます。タイトルに戻るには、選択画面の右上メニューで「タイトル」を選びます。
3. 解放済みで遷移先が設定済みのステージを決定すると、`SceneTransitionService` が入力をロックし、AppSceneのCanvasで暗転します。
4. `StageData` のゲーム本体と任意のUIを Addressables で Additive ロードします。準備できた時点で切り替え元のシーンを解放し、最終プレイIDを保存します。フェードイン後にゲームの操作を開始します。
5. 読み込みや初期化に失敗した場合は、途中までロードしたシーンを解放して元の画面に戻り、フェードと入力を復元します。

タイトル表示中は AppScene、選択画面では StageSelectScene、ゲーム中はゲーム本体を Active Scene にします。

Audio Listener は常駐する `AppScene` に1つ配置します。切り替え先のカメラに追加すると、暗転中に切り替え元と切り替え先が重なったときに重複します。

ページ送り、Arrow、ボタンの揺れと共通フェードの補間には LitMotion を使います。シーンのロードとアニメーションの完了待機には UniTask を使います。

## Scopeの親子関係

- `AppLifetimeScope` は `GamepadAssignments`、`StageCatalog`、`StageProgressService`、`StageUnlockService`、`StageLaunchContext`、`SceneTransitionService`、`ScreenFadeView`、`IGameShutdownService` を共有します。
- `SceneTransitionService` は `LifetimeScope.EnqueueParent` で App → Title、App → StageSelect、App → Stage → StageUI の親子関係を設定します。
- `SelectStageLifetimeScope` は既存UIを参照する `StageSelectView`、`StageSelectInput`、`StageSelectPresenter` とコントローラー割り当て画面を管理します。
- `GameLifetimeScope` は選択時の `StageData` を `StagePlaySession` に渡します。両プレイヤーがゴールすると、既存のクリアイベントでベストタイム・クリア回数・死亡回数を更新し、`GameUILifetimeScope` 側で結果を表示します。

## Editor で確認する

1. 確認したい保存済みのシーンを開いて Play します。Editor が先に `AppScene` を起動し、Hierarchy でロード済みだったシーンを Additive ロードします。編集中のアクティブシーンも再生時に引き継ぎます。
2. `test_nimi` または `test_gameui` を開いていた場合は、`test_nimi`、`test_gameui` の順で読み込みます。片方だけ開いて Play しても、コントローラー設定と死亡フェードを確認できます。
3. `AppScene` のみを開いて Play すると、タイトルから起動導線を確認できます。
4. Stop を押すと、再生前のシーン構成に戻ります。未保存の変更も再生に含めるには、Play 時のダイアログで保存します。

### ゲーム終了演出

タイトルの終了ボタンが `IGameShutdownService.RequestShutdown()` を呼びます。別シーンに終了ボタンを追加する場合も、親Scopeからこのインターフェースを受け取ります。確認画面がある場合は、確定して閉じた後に呼びます。

AppSceneの `ShutdownCanvas` は、共通暗転より前面に描画する Screen Space - Overlay のCanvasです。終了要求後、進行中の遷移とステージ記録の同期保存を完了し、入力を止めます。次に描画が完了した画面を一度取得し、左右のカメラやUIをまとめて横線と光点に圧縮します。消灯後は黒を維持して終了します。画面取得や演出の準備に失敗した場合は、共通暗転を利用します。

`AppLifetimeScope` の `Shutdown Settings` で、演出の有効化、各段階と黒画面の時間、暗さ、横線と光点の発光、音量とイージングを調整できます。電源OFF音を鳴らす場合は `Power Off Clip` を指定します。Editorで演出後にゲーム画面へ戻るには、`Editor Action` を `Restore Screen` に切り替えます。

### ステージ選択のデバッグ操作

Unity Editor の Play モードと Development Build で使えます。解放状態は選択画面を開いている間だけ保持し、通常のクリア記録からは独立しています。

| キー | 動作 |
| --- | --- |
| T を約0.7秒長押し | 表示中のページのボタンをすべてONにする |
| E＋X を約0.7秒同時に長押し | EXページをページ送りに追加し、EXのボタンをすべてOFFにする |
| S＋P を同時に押す | SPページをページ送りに追加し、SPのボタンをすべてOFFにする |

追加したEX／SPページへ移動してからTを長押しすると、そのページもすべてONになります。デバッグ操作が有効なとき、E単独のページ送りはキーを離した時に実行します。

## ステージを追加するとき

1. ゲーム本体と必要なUIを Addressables に登録し、`StageData` の `Stage Scene` と `Stage Ui Scene` を設定します。AppScene はビルドのシーン一覧に登録します。
2. ゲーム本体に `GameLifetimeScope` を配置し、プレイヤーとゴールを設定します。ゲームUIのシーンには `GameUILifetimeScope` を配置します。
3. 通常とEXの `StageData` は登録済みです。カテゴリと番号で選択画面のボタンに対応し、セーブは `Stage ID` を参照するため、データ登録後はIDを維持します。
4. SPを正式に追加する場合は、既存のSPグリッドに対応する `StageData` を登録します。SPの公開条件が決まったら解放判定とページの表示条件を追加します。

## Inspectorで調整する項目

| コンポーネント | 調整項目 |
| --- | --- |
| `StageSelectView` | Arrowのオフセット・往復幅・周期・移動時間・イージング。ページスライドの時間・距離・イージング。ロック時の揺れの強さ・時間・回数 |
| `SelectStageLifetimeScope` | スティックのデッドゾーン、方向入力の長押し開始時間と間隔 |
| `ScreenFadeView` | フェードの色、イン・アウトの時間、イージング |

一覧のゲームパッド操作はコントローラー設定で Red または Blue に登録した機器が対象です。キーボードの Tab または登録済みゲームパッドの Start でも右上メニューを開けます。Esc と B／○ はメニューを閉じる操作です。

## 参考

- [VContainer: Additiveシーンの親Scope指定](https://vcontainer.hadashikick.jp/scoping/generate-child-via-scene)
- [Unity: playModeStartScene](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/SceneManagement.EditorSceneManager-playModeStartScene.html)
