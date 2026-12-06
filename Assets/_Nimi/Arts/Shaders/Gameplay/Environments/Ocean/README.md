# Ocean

`Angle Trick/Ocean` は、URP の不透明カラーと深度から海面を合成するシェーダーです。平行投影を基準に、透視投影でも同じマテリアルを使えます。

## 導入

1. 画面を表示する URP Base Camera で **Depth Texture** と **Opaque Texture** を有効にします。カメラの設定を **Use Pipeline Settings** にする場合は、現在の Quality が使用する URP Asset 側で両方を有効にします。Opaque Downsampling は **None** を推奨します。
2. 上向きの水平 XZ メッシュに `Materials` 内のプリセットを割り当てます。既存のゲーム内シーンへ入れる場合は、対象ステージで MeshRenderer に割り当てます。試すだけなら `Samples/Ocean Test.unity` を開きます。
3. 頂点変位を使う場合は、最短波長あたり 6～8 分割を目安にします。隣接タイルは同じ高さ、波設定、境界の頂点間隔でそろえます。Mesh Bounds の Y 方向には `Wave Strength × (Wave Amplitude A + Wave Amplitude B)` 以上の上下余裕を持たせます。サンプルの `Ocean Grid.asset` は 16 m 四方を 64 分割し、変位用の上下余裕を含みます。
4. 泡・屈折・吸収の対象には不透明、または Alpha Clip で深度を書くマテリアルを使います。環境反射には Reflection Probe を配置できます。

現在の PC Quality は `PC_RPAsset` を使用します。Depth Texture と Opaque Texture は有効で、Opaque Downsampling は None、Render Scale は 1、SRP Batcher は有効です。`PC_Renderer` は Forward+、コピー深度は After Opaques です。URP 17.7.0 は Render Graph で描画します。この海は標準の不透明後のテクスチャを参照し、Renderer Feature の登録は不要です。

実装対象は `6000.7.0b11 (9a8d8be46479)` です。既存ステージは `GameCameraController` と Cinemachine で平行投影のズームと 90 度回転を行います。海は URP から各カメラの行列を取得するため、既存のカメラ操作への配線は不要です。試作の Water Shader Graph、PC Renderer のプレイヤー描画・デカール・SSAO、ゲームシーンおよび Build Settings の編集は発生しません。

## マテリアル

距離の m はワールド 1 単位を 1 m とした表記です。色の Alpha 成分は使わず、泡の透過は **Foam Opacity** で調整します。

| グループ | 調整の目安 |
| --- | --- |
| Surface | **Shallow / Deep / Abyss Color** は浅瀬から遠方までの水の色。**Surface Tint** は水の色全体に乗算する色。 |
| Waves | **Amplitude** は各波の最大高さ、**Length** は波長、**Speed** は進行速度。**Direction** ベクトルの最初の 2 成分をワールド X/Z に割り当てる。**Wave Strength** は両波の高さと傾きをまとめて調整。**Vertex Displacement** を解除するとメッシュは平らなまま、法線で波を描く。**Normal Tiling** は 1 m あたりの繰り返し数。**Normal Scroll Speed** は m/s。 |
| Foam | **Width** は垂直水深を基準にした泡の幅。**Intensity** は模様の濃さ、**Opacity** は最終的な混合量、**Softness** は縁の勾配。**Noise Scale / Speed** はセル/m とセル/秒。**Distortion** は輪郭の乱れ、**Pulse Strength** は幅の時間変化。必要なら **Use Foam Texture** を有効にし、Repeat 設定のテクスチャを指定する。R チャンネルの明るさを泡の強さに掛ける。 |
| Refraction | **Strength** は画面高さに対する変位量。**Scale** は細かい揺れの回数/m、**Speed** は m/s。**Depth Influence** は変位が十分強くなるまでの視線方向の距離で、0 は距離による減衰を無効にする。**Edge Fade** は画面端の減衰範囲。 |
| Depth and Absorption | **Depth Color Distance** までに Deep、3 倍までに Abyss へ遷移する。**Absorption Density** は 1/m。**Visibility Distance** は追加の遠距離フェードが最大になる視線方向の距離で、**Depth Fade Strength** がその強さを調整する。**Submerged Fade Start / End** は輪郭の消失が始まる／完了する垂直水深。End が 0 の場合はこのフェードを無効にする。 |
| Lighting | **Smoothness** は反射の鋭さ、**Specular Strength** は Main Light のハイライト、**Fresnel Power** は斜めからの反射の出方。**Reflection Strength** は環境反射量、**Receive Main Light Shadows** は直接光と泡への影の影響。 |
| Caustics | **Enable Caustics** で切替。**Scale** は細かさ（周期/m）、**Speed** は移動速度（m/s）、**Depth Fade** で光の筋が消える水深を指定する。**Color / Intensity** で光の色と強さを調整する。 |

| プリセット | 用途と初期値 |
| --- | --- |
| Clear Ocean | 水中形状を確認しやすい基準。吸収 0.29/m、視認距離 12 m、泡幅 0.34 m、屈折 0.030。 |
| Deep Ocean | 暗い深海。吸収 0.66/m、視認距離 7 m、反射 0.80。垂直水深 1.25 m から物体の明暗と周囲との色差を弱め、4.5 m で深海色に溶け込ませる。 |
| Stylized Ocean | 明るい青緑と強い白泡。泡幅 0.48 m、屈折 0.045、波の強さ 1.35。 |
| Minimal Ocean | 幾何学的な浅瀬。頂点変位とコースティクスを無効にし、泡幅 0.22 m。 |
| Low Cost Ocean | 広い水面や負荷測定用。頂点変位、法線テクスチャ、屈折、環境反射、コースティクス、影の参照を省略し、波の解析法線と泡を使用。 |

## テストシーン

`Samples/Ocean Test.unity` を単独で開いて Play します。Game ビューにフォーカスを置きます。Hierarchy の `Opaque Geometry` に、水上、接触、浅瀬、深海、完全水没、移動、密集を確認するブロックがあります。4 枚の水面タイルでワールド座標の継ぎ目を確認できます。

| 操作 | 機能 |
| --- | --- |
| Q / E | 90 度ずつ滑らかに回転 |
| ← / → | 連続回転 |
| ↑ / ↓ | 俯角変更 |
| W / A / S / D | パン |
| ホイール / − / = | ズーム |
| P / Home | 投影方式を切替 / 初期カメラに戻す |
| 1 ～ 5 | 表の順にプリセットを切替 |

解像度は Game ビュー、Near / Far は各カメラ、Render Scale は使用中の URP Asset で切り替えます。水面の各機能はマテリアルの **Debug Mode** から確認できます。

| Debug Mode | 表示 |
| --- | --- |
| Composite / Normal | 合成結果 / ワールド法線を RGB 化 |
| Scene Depth | カメラの生デバイス深度。DirectX の reversed Z では近いほど白い。 |
| Reconstructed World Position | X/Y/Z の 1 m ごとの繰り返しを RGB 化。 |
| Water Depth / Water Optical Thickness | 垂直水深 / 視線通過距離。白はそれぞれ Depth Color Distance / Visibility Distance 相当。 |
| Foam Mask | 白いほど泡が濃い。 |
| Refraction Offset | 平坦な灰色が変位なし。RG が画面 XY のサンプル変位。 |
| Refraction Validity | 緑は変位を採用、赤は元の UV に復帰、黒は候補なし。 |
| Absorption / Caustics | 白いほど水中の色が見えにくい（Submerged Fade を含む） / 吸収前の投影光。 |

## 計算と構成

- `OceanDepth.hlsl` は **SampleSceneDepth** の値をプラットフォームの NDC 深度に合わせ、**ComputeWorldSpacePosition** と **UNITY_MATRIX_I_VP** で逆投影します。UV は Render Scale を反映した **GetNormalizedScreenSpaceUV** を使用します。視線は **GetWorldSpaceViewDir** で取得するため、平行投影では光線が平行になります。
- `OceanWave.hlsl` は世界 XZ に固定した 2 波の高さと偏微分を評価し、スクロールする 2 枚の法線に合成します。泡は `OceanFoam.hlsl` で、変位後の水面と再構築した不透明面から毎ピクセル生成します。ブロックの移動へは次の深度テクスチャ更新で追従します。
- `OceanRefraction.hlsl` は法線を画面 XY に変換し、移動先で深度を取り直します。移動先の視線と局所水面の交点、再構築深度、物体の真上の波高で判定し、画面外・手前・水上の候補は元の UV で描画します。
- `OceanAbsorption.hlsl` は垂直水深で水の色を決め、視線距離に対して Beer–Lambert の透過率 `exp(-density × distance)` を適用します。クリア深度は Abyss Color で描画します。 `OceanCaustics.hlsl` は採用した不透明点のワールド XZ に光模様を投影し、`OceanLighting.hlsl` は URP の主光源・シャドウマップ・Reflection Probe を使用します。
- `OceanForwardPass.hlsl` が上記を 1 パスで合成します。Queue は 2900、Blend Off、ZWrite Off、ZTest LEqual、Cull Back です。 `OceanInput.hlsl` は SRP Batcher 用にマテリアル定数を `UnityPerMaterial` に集約しています。

## パフォーマンスと制約

- 水面に対する追加パスや専用 Render Texture、ブロックごとの CPU 処理はありません。通常は深度を 1 回、屈折候補で最大もう 1 回、透過成分がある場合にカラーを 1 回サンプルします。詳細法線 2 サンプル、任意の泡テクスチャ、影と環境反射の参照はマテリアルから省略できます。画面占有率の大きい水面では GPU Profiler で標準の深度・カラーコピーを含めて計測してください。検証シーンのリアルタイム Probe は開始時に更新します。
- 泡の判定に使えるのは画面から見える最前面の不透明深度です。ブロックの隠れた側面や画面外の接触は取得できず、水面に近い完全水没面にも泡が出る場合があります。泡を厳密に接触境界に限定する場合は、水面近傍のオブジェクトを描く接触マスクを Render Graph パスで追加する余地があります。
- 屈折は画面内の単一深度と局所水面を使う近似です。遮蔽物の裏側やフレーム外の色は取得できません。Opaque Texture をダウンサンプリングすると、色に混入したシルエットを深度で完全に除けないため、None を推奨します。
- 水面上から見下ろす設定を対象とします。水中カメラ、重なる複数水面、水中の Transparent マテリアルには別の合成処理が必要です。水中 Transparent を拡張する場合は、専用のカラー・深度取得順序を設計してください。

## 検証結果

- Windows の Unity Editor（Direct3D 11）で、現在の `PC_RPAsset` を使って検証シーンを描画しました。平行投影と透視投影、平行投影の 360 度スイープ（10 度刻みの 36 フレーム）、パン、ズーム、俯角、Near / Far、解像度、Render Scale 1.00 / 0.72、Low Cost プリセットを確認しました。
- Direct3D 12 は同じ Unity / URP バージョンの隔離プロジェクトで、Forward+、Depth Texture、Opaque Texture を有効にして確認しました。初回のオフスクリーン描画では不透明ブロックが同じ色に見えました。シェーダーを同期コンパイルして初期化後に撮り直し、平行投影と透視投影の両方で水面とブロックの色を確認しました。
- 水上ブロック単体では泡と屈折を切り替えても差分がなく、接触ブロックでは時間経過と移動によって泡のマスクが変化しました。屈折の採用とフォールバック、浅い位置から深い位置への吸収増加、コースティクスを確認しました。
- Ocean のシェーダー診断と C# 再コンパイルはエラー・警告ともに 0 件で、SRP Batcher 互換、Debug Mode の Inspector ドロワーの生成を確認しました。製品 Player のビルドと実機計測、GPU フレーム時間の測定は未実施です。
