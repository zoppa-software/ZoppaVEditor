Option Strict On
Option Explicit On

Imports System.Globalization
Imports System.Resources

''' <summary>
''' UI文字列のキーを定義する列挙型です。
''' </summary>
Friend Enum TextKey
    ' コマンド使用方法
    Usage
    ' 対話型ターミナル要件エラー
    InteractiveTerminalRequired
    ' ターミナルモード切替失敗
    TerminalModeFailed
    ' 読み込み中表示
    Loading
    ' ファイル名必須エラー
    FilenameRequired
    ' 保存完了メッセージ
    Saved
    ' 想定外引数エラー
    UnexpectedArgument
    ' 未保存変更の警告
    UnsavedChanges
    ' 不明コマンドエラー
    UnknownCommand
    ' ノーマルモード表示
    CursorPosition
    ' 挿入モード表示
    InsertMode
    ' ファイル名なし表示
    NoFilename
    ' 変更ありマーカー
    ModifiedMarker
    ' ステータス行書式
    StatusLine
    ' ヘルプ本文
    HelpContent
    ' ヘルプフッター
    HelpFooter
    ' 管理者権限昇格前の未保存警告
    AdminUnsavedChanges
    ' 既に管理者権限で実行中
    AdminAlreadyElevated
    ' 管理者再起動キャンセル
    AdminRestartCancelled
    ' 管理者再起動失敗
    AdminRestartFailed
    ' 未保存変更ありのファイルオープン警告
    OpenUnsavedChanges
    ' 検索文字列が見つからないメッセージ
    SearchNotFound
    ' 指定行番号範囲外エラー
    LineNumberOutOfRange
    ' Undo対象なしメッセージ
    NothingToUndo
    ' Redo対象なしメッセージ
    NothingToRedo
    ' 履歴選択モード表示
    HistoryMode
    ' 行単位のビジュアル選択モード表示
    VisualLineMode
    ' 文字単位のビジュアル選択モード表示
    VisualCharacterMode
    ' コピー完了メッセージ
    Copied
    ' コピー対象なしメッセージ
    NothingToCopy
    ' クリップボードコピー失敗メッセージ
    ClipboardCopyFailed
    ' 貼り付け対象なしメッセージ
    NothingToPaste
    ' クリップボード貼り付け失敗メッセージ
    ClipboardPasteFailed
End Enum

''' <summary>
''' UI文字列の取得と書式化を提供するモジュールです。
''' </summary>
Friend Module UiText
    Private ReadOnly resources As New ResourceManager(GetType(UiText).Namespace & ".UiStrings", GetType(UiText).Assembly)

    ''' <summary>
    ''' 指定されたキーに対応するUI文字列を取得します。
    ''' 文字列が見つからない場合はMissingManifestResourceExceptionをスローします。
    ''' 文字列の書式設定が必要な場合はFormatTextメソッドを使用してください。
    ''' </summary>
    ''' <param name="key">取得対象のテキストキー。</param>
    ''' <returns>キーに対応するUI文字列。</returns>
    Public Function GetText(key As TextKey) As String
        Dim name = key.ToString()
        Dim value = resources.GetString(name)

        If value Is Nothing Then
            Throw New MissingManifestResourceException(name)
        End If
        Return value
    End Function

    ''' <summary>
    ''' 指定されたキーに対応するUI文字列を取得し、指定された引数で書式設定します。
    ''' </summary>
    ''' <param name="key">取得対象のテキストキー。</param>
    ''' <param name="arguments">書式化に使用する引数。</param>
    ''' <returns>引数で書式化されたUI文字列。</returns>
    Public Function FormatText(key As TextKey, ParamArray arguments As Object()) As String
        Return String.Format(CultureInfo.CurrentCulture, GetText(key), arguments)
    End Function

End Module
