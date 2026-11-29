# ZoppaVEditor

ZoppaVEditor は、Windows の対話型ターミナルで動く VB.NET 製の vi 風テキストエディタです。

## ビルドと起動

実行には .NET Framework 4.8 が必要です。ソースからビルドする場合は .NET Framework 4.8 Developer Pack と、.slnx に対応した .NET SDK（例として .NET 10 SDK）を用意してください。

リポジトリのルートから PowerShell で実行します。

```powershell
dotnet restore .\ZoppaVEditor.slnx
dotnet build .\ZoppaVEditor.slnx -c Release
.\ZoppaVEditor\bin\Release\net48\zv.exe memo.txt
```

ファイル名を省略すると空のバッファが開きます。指定したファイルが存在しない場合は、保存時に作成されます。文字コードを省略すると Windows のシステム既定のコードページを使います。UTF-8 などを指定する場合は次のように起動します。

```powershell
.\ZoppaVEditor\bin\Release\net48\zv.exe --encoding utf-8 "作業 メモ.txt"
```

起動時のヘルプは `--help` または `-h` で表示できます。

## 基本操作

起動時はノーマルモードです。コマンドは Enter で実行します。

| 操作 | 内容 |
| --- | --- |
| `h` `j` `k` `l`、矢印キー | カーソルを移動 |
| `i` / `a` / `I` | カーソル位置 / 直後 / 行頭から挿入 |
| `Enter` / `Backspace` / `Delete`（挿入中） | 改行 / 直前の文字を削除 / カーソル位置の文字を削除 |
| `o` | 現在行の下に空行を作り、その行の先頭から挿入 |
| `Esc` | ノーマルモードに戻る |
| `x` / `dd` | カーソル位置の文字 / 現在の行を削除 |
| `/検索語` / `n` / `N` | 検索 / 次の一致 / 前の一致 |
| `v` / `V` | 文字単位 / 行単位で選択 |
| `yy` / 選択中の `y` | 現在の行 / 選択範囲をコピー |
| `p` / `P` | カーソルの直後 / 直前に貼り付け |
| `u` / `Ctrl+r` | 取り消し / やり直し |
| `:e ファイル名` | ファイルを開く。文字コード指定は `:e ++enc=utf-8 ファイル名` |
| `:w [ファイル名]` / `:wq [ファイル名]` | 保存 / 保存して終了 |
| `:q` / `:q!` | 未保存の変更がなければ終了 / 変更を破棄して終了 |
| `:help` | 操作一覧を表示 |

## テスト

```powershell
dotnet test .\ZoppaVEditor.Tests\ZoppaVEditor.Test.vbproj -c Release
```

内部構成とファイル入出力の詳細は [設計書](design_doc.md) を参照してください。
