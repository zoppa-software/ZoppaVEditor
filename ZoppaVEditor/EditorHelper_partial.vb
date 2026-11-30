Option Strict On
Option Explicit On
Imports System.IO
Imports System.Text

Partial Public Class Editor

    ''' <summary>
    ''' エディターの入力モードを表します。
    ''' </summary>
    Private Enum EditorMode

        ''' <summary>通常モードです。</summary>
        Normal

        ''' <summary>挿入モードです。</summary>
        Insert

        ''' <summary>コマンド入力モードです。</summary>
        Command

        ''' <summary>検索モードです。</summary>
        Search

        ''' <summary>ヘルプ表示モードです。</summary>
        Help

        ''' <summary>行選択のビジュアルモードです。</summary>
        VisualLine

        ''' <summary>文字選択のビジュアルモードです。</summary>
        VisualCharacter

    End Enum

    ''' <summary>
    ''' 各入力モードの状態と表示方法を定義します。
    ''' </summary>
    Private Interface IEditorStatus

        ''' <summary>
        ''' 入力モードの種類を取得します。
        ''' </summary>
        ReadOnly Property Mode As EditorMode

        ''' <summary>
        ''' ステータス行に入力プロンプトを表示するかどうかを取得します。
        ''' </summary>
        ReadOnly Property IsPrompting As Boolean

        ''' <summary>
        ''' 入力中のテキストと先頭の入力記号を含むプロンプトを取得します。
        ''' </summary>
        ReadOnly Property Prompt As String

        ''' <summary>
        ''' キー処理後に、カーソルが行の最後の文字を越えないよう補正するかどうかを取得します。
        ''' </summary>
        ReadOnly Property IsEndOfLine As Boolean

        ''' <summary>
        ''' 現在のモードが範囲選択中かどうかを取得します。
        ''' </summary>
        ReadOnly Property IsSelectionActive As Boolean

        ''' <summary>
        ''' 現在のモードの画面を描画するための文字列を生成します。
        ''' </summary>
        ''' <param name="width">端末の表示幅（列数）。</param>
        ''' <param name="height">端末の表示高（行数）。</param>
        ''' <returns>端末制御シーケンスを含む描画用文字列。</returns>
        Function Render(width As Integer, height As Integer) As String

        ''' <summary>
        ''' ステータス行に表示するモード名またはカーソル位置の文言を取得します。
        ''' </summary>
        ''' <param name="row">カーソルがある行の 0 始まりのインデックス。</param>
        ''' <param name="lineCount">編集バッファの総行数。</param>
        ''' <param name="cursor">行頭からカーソルまでの表示幅（端末の列数）。</param>
        ''' <returns>ステータス行のラベル。</returns>
        Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String

    End Interface

    ''' <summary>
    ''' 通常モード時の状態表示を提供します。
    ''' </summary>
    Private NotInheritable Class EditorNormalStatus
        Implements IEditorStatus

        ''' <summary>
        ''' 親エディターの参照です。
        ''' </summary>
        Private ReadOnly owner As Editor

        ''' <summary>
        ''' 通常モード状態の表示ヘルパーを初期化します。
        ''' </summary>
        ''' <param name="owner">親エディター。</param>
        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        ''' <summary>
        ''' 現在の入力モードを取得します。
        ''' </summary>
        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return EditorMode.Normal
            End Get
        End Property

        ''' <summary>
        ''' プロンプト入力中かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' プロンプト文字列を取得します。
        ''' </summary>
        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return ""
            End Get
        End Property

        ''' <summary>
        ''' 行末補正を行うかどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return True
            End Get
        End Property

        ''' <summary>
        ''' 選択範囲が有効かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' ステータス行に表示するカーソル位置ラベルを取得します。
        ''' </summary>
        ''' <param name="row">現在行の0始まりインデックス。</param>
        ''' <param name="lineCount">総行数。</param>
        ''' <param name="cursor">現在列の0始まりインデックス。</param>
        ''' <returns>ステータス表示文字列。</returns>
        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function

        ''' <summary>
        ''' 通常モードの画面描画文字列を生成します。
        ''' </summary>
        ''' <param name="width">表示幅。</param>
        ''' <param name="height">表示高。</param>
        ''' <returns>描画文字列。</returns>
        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Return Me.owner.EditorRender(width, height)
        End Function
    End Class

    ''' <summary>
    ''' ヘルプ表示モード時の状態表示を提供します。
    ''' </summary>
    Private NotInheritable Class HelpViewStatus
        Implements IEditorStatus

        ''' <summary>
        ''' ヘルプ表示の先頭行オフセットです。
        ''' </summary>
        Private top As Integer

        ''' <summary>
        ''' ヘルプ表示の先頭列オフセットです。
        ''' </summary>
        Private left As Integer

        ''' <summary>
        ''' 親エディターの参照です。
        ''' </summary>
        Private ReadOnly owner As Editor

        ''' <summary>
        ''' 通常モード状態の表示ヘルパーを初期化します。
        ''' </summary>
        ''' <param name="owner">親エディター。</param>
        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        ''' <summary>
        ''' 現在の入力モードを取得します。
        ''' </summary>
        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return EditorMode.Help
            End Get
        End Property

        ''' <summary>
        ''' プロンプト入力中かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' プロンプト文字列を取得します。
        ''' </summary>
        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return ""
            End Get
        End Property

        ''' <summary>
        ''' 行末補正を行うかどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' 選択範囲が有効かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' ヘルプ画面の表示位置を初期状態に戻します。
        ''' </summary>
        Public Sub Reset()
            top = 0
            left = 0
        End Sub

        ''' <summary>
        ''' ヘルプ画面のスクロール操作を処理します。
        ''' </summary>
        ''' <param name="key">処理対象のキー。</param>
        Public Sub HandleKey(key As ConsoleKey)
            Select Case key
                Case ConsoleKey.Escape
                    owner._mode = owner.normalState
                Case ConsoleKey.UpArrow
                    top = Math.Max(0, top - 1)
                Case ConsoleKey.DownArrow
                    top += 1
                Case ConsoleKey.LeftArrow
                    left = Math.Max(0, left - 1)
                Case ConsoleKey.RightArrow
                    left += 1
            End Select
        End Sub

        ''' <summary>
        ''' ステータス行に表示するカーソル位置ラベルを取得します。
        ''' </summary>
        ''' <param name="row">現在行の0始まりインデックス。</param>
        ''' <param name="lineCount">総行数。</param>
        ''' <param name="cursor">現在列の0始まりインデックス。</param>
        ''' <returns>ステータス表示文字列。</returns>
        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function

        ''' <summary>
        ''' ヘルプ画面の描画文字列を生成します。
        ''' </summary>
        ''' <param name="width">表示幅。</param>
        ''' <param name="height">表示高。</param>
        ''' <returns>描画文字列。</returns>
        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Dim escape = ChrW(27) & "["
            Dim usableWidth = Math.Max(1, width - 1)
            Dim visibleRows = height - 1
            Dim helpLines = GetText(TextKey.HelpContent).Split(ChrW(10))

            ' スクロール位置が表示可能範囲を超えないように補正
            top = Math.Min(top, Math.Max(0, helpLines.Length - visibleRows))
            left = Math.Min(left, Math.Max(0, helpLines.Max(AddressOf DisplayWidth) - usableWidth))

            ' ヘルプ本文を画面全体に描画
            Dim screen As New StringBuilder(escape & "?25l")
            For index = 0 To visibleRows - 1
                Dim line = If(index + top < helpLines.Length, helpLines(index + top), String.Empty)
                screen.Append(escape & (index + 1) & ";1H" & Clip(line, left, usableWidth) & escape & "K")
            Next

            ' フッターを描画
            screen.Append(escape & height & ";1H" & Clip(GetText(TextKey.HelpFooter), 0, usableWidth) & escape & "K")

            Return screen.ToString()
        End Function
    End Class

    ''' <summary>
    ''' 挿入モード時の編集操作と編集履歴管理を提供します。
    ''' </summary>
    Private NotInheritable Class EditOperationsStatus
        Implements IEditorStatus

        ''' <summary>
        ''' 親エディターの参照です。
        ''' </summary>
        Private ReadOnly owner As Editor

        ''' <summary>
        ''' Undo 用の編集履歴です。
        ''' </summary>
        Private ReadOnly undoHistory As New Stack(Of EditState)

        ''' <summary>
        ''' Redo 用の編集履歴です。
        ''' </summary>
        Private ReadOnly redoHistory As New Stack(Of EditState)

        ''' <summary>
        ''' 次に割り当てるリビジョン番号です。
        ''' </summary>
        Private nextRevision As Long

        ''' <summary>
        ''' 現在のリビジョン番号です。
        ''' </summary>
        Private revision As Long

        ''' <summary>
        ''' 保存済み時点のリビジョン番号です。
        ''' </summary>
        Private savedRevision As Long

        ''' <summary>
        ''' 挿入モードの編集グループが開いているかどうかです。
        ''' </summary>
        Private insertGroupOpen As Boolean

        ''' <summary>
        ''' 挿入モード状態のヘルパーを初期化します。
        ''' </summary>
        ''' <param name="owner">親エディター。</param>
        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        ''' <summary>
        ''' 現在の入力モードを取得します。
        ''' </summary>
        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return EditorMode.Insert
            End Get
        End Property

        ''' <summary>
        ''' プロンプト入力中かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' プロンプト文字列を取得します。
        ''' </summary>
        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return ""
            End Get
        End Property

        ''' <summary>
        ''' 選択範囲が有効かどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' 行末補正を行うかどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' 未保存の変更があるかどうかを取得します。
        ''' </summary>
        Public ReadOnly Property IsDirty As Boolean
            Get
                Return revision <> savedRevision
            End Get
        End Property

        ''' <summary>
        ''' 指定キーに応じて挿入開始位置を調整し、挿入モードへ遷移します。
        ''' </summary>
        ''' <param name="keyChar">挿入開始キー。</param>
        Public Sub StartInsert(keyChar As Char)
            Select Case keyChar
                Case "a"c
                    owner.column = NextColumn(owner.GetLine(owner.row), owner.column)
                Case "I"c
                    owner.column = 0
                Case "o"c
                    owner.editing.BeginChange()
                    owner.lines.Insert(owner.row + 1, Array.Empty(Of Byte)())
                    owner.row += 1
                    owner.column = 0
            End Select
            owner._mode = Me
        End Sub

        ''' <summary>
        ''' 挿入モードを終了し、ノーマルモードへ戻します。
        ''' </summary>
        Public Sub EndInsert()
            owner.column = PreviousColumn(owner.GetLine(owner.row), owner.column)
            owner.editing.EndInsertGroup()
            owner._mode = owner.normalState
        End Sub

        ''' <summary>
        ''' カーソル位置の1文字を削除します。
        ''' </summary>
        Public Sub DeleteCharacter()
            Dim line = owner.GetLine(owner.row)
            If owner.column < line.Length Then
                owner.editing.BeginChange()
                owner.lines(owner.row) = ReplaceBytes(line, owner.column,
                                                      NextColumn(line, owner.column),
                                                      Array.Empty(Of Byte)())
            End If
        End Sub

        ''' <summary>
        ''' 現在行を削除します。
        ''' </summary>
        Public Sub DeleteCurrentLine()
            ' 既に空の1行のみの場合は削除対象がないため終了
            If owner.lines.Count = 1 AndAlso owner.lines(0).Length = 0 Then
                Return
            End If

            ' 編集履歴を開始して行削除を実行
            owner.editing.BeginChange()
            If owner.lines.Count = 1 Then
                owner.lines(0) = Array.Empty(Of Byte)()
            Else
                owner.lines.RemoveAt(owner.row)
                owner.row = Math.Min(owner.row, owner.lines.Count - 1)
            End If

            ' 削除後は行頭にカーソルを移動
            owner.column = 0
        End Sub

        ''' <summary>
        ''' 挿入モード中のキー入力を処理します。
        ''' </summary>
        ''' <param name="key">処理対象のキー。</param>
        ''' <param name="inputText">入力された文字列。</param>
        Public Sub HandleKey(key As ConsoleKey, inputText As String)
            Select Case key
                Case ConsoleKey.Escape
                    ' 挿入モードを終了してノーマルモードへ戻す
                    EndInsert()

                Case ConsoleKey.Enter
                    ' 現在位置で行を分割して次の行へ移動
                    Dim line = owner.GetLine(owner.row)
                    owner.editing.BeginChange()
                    owner.lines(owner.row) = Slice(line, 0, owner.column)
                    owner.lines.Insert(owner.row + 1, Slice(line, owner.column, line.Length - owner.column))
                    owner.row += 1
                    owner.column = 0
                    owner.editing.EndInsertGroup()

                Case ConsoleKey.Backspace
                    ' ファイル先頭では削除できないため終了
                    If owner.row = 0 AndAlso owner.column = 0 Then Return

                    ' 編集対象の現在行を取得
                    Dim line = owner.GetLine(owner.row)

                    ' 削除操作を編集履歴に記録
                    owner.editing.BeginChange()
                    If owner.column > 0 Then
                        ' カーソル直前の1文字を削除
                        Dim previous = PreviousColumn(line, owner.column)
                        owner.lines(owner.row) = ReplaceBytes(line, previous, owner.column, Array.Empty(Of Byte)())
                        owner.column = previous
                        If IsWhiteSpace(line, previous) Then
                            owner.editing.EndInsertGroup()
                        End If
                    Else
                        ' 行頭では前行と結合してカーソルを移動
                        Dim precedingLine = owner.GetLine(owner.row - 1)
                        owner.column = precedingLine.Length
                        owner.lines(owner.row - 1) = precedingLine.Concat(line).ToArray()
                        owner.lines.RemoveAt(owner.row)
                        owner.row -= 1
                        owner.editing.EndInsertGroup()
                    End If

                Case ConsoleKey.Delete
                    Dim line = owner.GetLine(owner.row)
                    If owner.column < line.Length Then
                        ' カーソル位置の1文字を削除
                        owner.editing.BeginChange()
                        owner.lines(owner.row) = ReplaceBytes(line, owner.column, NextColumn(line, owner.column), Array.Empty(Of Byte)())
                        If IsWhiteSpace(line, owner.column) Then
                            owner.editing.EndInsertGroup()
                        End If
                    ElseIf owner.row + 1 < owner.lines.Count Then
                        ' 行末では次行と結合して削除相当の動作を行う
                        owner.editing.BeginChange()
                        owner.lines(owner.row) = line.Concat(owner.GetLine(owner.row + 1)).ToArray()
                        owner.lines.RemoveAt(owner.row + 1)
                        owner.editing.EndInsertGroup()
                    End If

                Case Else
                    ' 通常文字入力はテキスト挿入処理へ委譲
                    If String.IsNullOrEmpty(inputText) Then Return
                    InsertInput(bufferEncoding.GetBytes(inputText))
            End Select
        End Sub

        ''' <summary>
        ''' 入力バイト列を単語境界で分割しながら挿入します。
        ''' </summary>
        ''' <param name="bytes">挿入するUTF-8バイト列。</param>
        Private Sub InsertInput(bytes As Byte())
            Dim start = 0
            Dim index = 0

            ' 文字単位で走査して空白境界ごとに挿入グループを区切る
            While index < bytes.Length
                ' 次の文字開始位置を算出
                Dim following = NextColumn(bytes, index)

                ' 空白文字に到達したらそこまでを挿入して編集グループを確定
                If IsWhiteSpace(bytes, index) Then
                    InsertText(Slice(bytes, start, following - start))
                    owner.editing.EndInsertGroup()
                    start = following
                End If
                index = following
            End While

            ' 空白を含まない入力または末尾の未挿入部分を反映
            If start = 0 Then
                ' 全体を一括挿入
                InsertText(bytes)
            ElseIf start < bytes.Length Then
                ' 最後の区切り位置以降を挿入
                InsertText(Slice(bytes, start, bytes.Length - start))
            End If
        End Sub

        ''' <summary>
        ''' 現在行のカーソル位置へバイト列を挿入します。
        ''' </summary>
        ''' <param name="inserted">挿入するバイト列。</param>
        Private Sub InsertText(inserted As Byte())
            Dim line = owner.GetLine(owner.row)
            owner.editing.BeginChange()
            owner.lines(owner.row) = ReplaceBytes(line, owner.column, owner.column, inserted)
            owner.column += inserted.Length
        End Sub

        ''' <summary>
        ''' ステータス行に表示するモードラベルを取得します。
        ''' </summary>
        ''' <param name="row">現在行の0始まりインデックス。</param>
        ''' <param name="lineCount">総行数。</param>
        ''' <param name="cursor">現在列の0始まりインデックス。</param>
        ''' <returns>ステータス表示文字列。</returns>
        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return GetText(TextKey.InsertMode)
        End Function

        ''' <summary>
        ''' 挿入モード時の画面描画文字列を生成します。
        ''' </summary>
        ''' <param name="width">表示幅。</param>
        ''' <param name="height">表示高。</param>
        ''' <returns>描画文字列。</returns>
        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        ''' <summary>
        ''' 直前の編集操作を取り消します。
        ''' </summary>
        Public Sub Undo()
            RestoreEdit(undoHistory, redoHistory, TextKey.NothingToUndo)
        End Sub

        ''' <summary>
        ''' 取り消した編集操作をやり直します。
        ''' </summary>
        Public Sub Redo()
            RestoreEdit(redoHistory, undoHistory, TextKey.NothingToRedo)
        End Sub

        ''' <summary>
        ''' 挿入モードの編集グループを終了します。
        ''' </summary>
        Public Sub EndInsertGroup()
            insertGroupOpen = False
        End Sub

        ''' <summary>
        ''' 現在のリビジョンを保存済みリビジョンとして記録します。
        ''' </summary>
        Public Sub MarkSaved()
            savedRevision = revision
        End Sub

        ''' <summary>
        ''' 編集履歴とリビジョン情報を初期状態に戻します。
        ''' </summary>
        Public Sub Reset()
            undoHistory.Clear()
            redoHistory.Clear()
            revision = 0
            savedRevision = 0
            nextRevision = 0
        End Sub

        ''' <summary>
        ''' 変更開始時に履歴とリビジョンを更新します。
        ''' </summary>
        Public Sub BeginChange()
            ' 検索ハイライトの再計算が必要になるため一致情報を無効化
            owner.search.InvalidateMatches()
            If owner.mode = EditorMode.Insert AndAlso insertGroupOpen Then
                Return
            Else
                ' 変更前状態をUndo履歴へ退避し、Redo履歴は破棄
                undoHistory.Push(New EditState(owner.lines, owner.row, owner.column, revision))
                redoHistory.Clear()

                ' 新しい変更リビジョンを採番
                nextRevision += 1
                revision = nextRevision

                ' 挿入モード中は連続入力を1グループとして扱う
                insertGroupOpen = (owner.mode = EditorMode.Insert)
            End If
        End Sub

        ''' <summary>
        ''' 指定した履歴スタックから編集状態を復元します。
        ''' </summary>
        ''' <param name="source">復元元の履歴スタック。</param>
        ''' <param name="destination">現在状態を退避する履歴スタック。</param>
        ''' <param name="emptyMessage">復元元が空の場合に表示するメッセージキー。</param>
        Private Sub RestoreEdit(source As Stack(Of EditState), destination As Stack(Of EditState), emptyMessage As TextKey)
            ' 復元元が空の場合はメッセージを表示して終了
            If source.Count = 0 Then
                owner.message = GetText(emptyMessage)
                Return
            End If

            ' 現在状態を遷移先履歴へ退避（Undo/Redoの往復用）
            destination.Push(New EditState(owner.lines, owner.row, owner.column, revision))

            ' 復元元から状態を取り出して編集内容を巻き戻し／やり直し
            Dim state = source.Pop()
            owner.lines = state.Lines
            owner.row = state.Row
            owner.column = state.Column
            revision = state.Revision
            owner.search.InvalidateMatches()
        End Sub

        ''' <summary>
        ''' Undo/Redo 復元用の編集状態を保持します。
        ''' </summary>
        Private NotInheritable Class EditState
            ''' <summary>
            ''' 編集時点の行データです。
            ''' </summary>
            Public ReadOnly Lines As List(Of Byte())

            ''' <summary>
            ''' 編集時点の行位置です。
            ''' </summary>
            Public ReadOnly Row As Integer

            ''' <summary>
            ''' 編集時点の列位置です。
            ''' </summary>
            Public ReadOnly Column As Integer

            ''' <summary>
            ''' 編集時点のリビジョン番号です。
            ''' </summary>
            Public ReadOnly Revision As Long

            ''' <summary>
            ''' 編集状態スナップショットを初期化します。
            ''' </summary>
            ''' <param name="lines">行データ。</param>
            ''' <param name="row">行位置。</param>
            ''' <param name="column">列位置。</param>
            ''' <param name="revision">リビジョン番号。</param>
            Public Sub New(lines As List(Of Byte()), row As Integer, column As Integer, revision As Long)
                Me.Lines = New List(Of Byte())(lines)
                Me.Row = row
                Me.Column = column
                Me.Revision = revision
            End Sub
        End Class

    End Class

    Private NotInheritable Class VisualSelectionStatus
        Implements IEditorStatus

        Private ReadOnly owner As Editor
        Private anchorRow As Integer
        Private anchorColumn As Integer
        Private linewise As Boolean

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return If(linewise, EditorMode.VisualLine, EditorMode.VisualCharacter)
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return ""
            End Get
        End Property

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return True
            End Get
        End Property

        Public Sub Start(linewise As Boolean)
            Me.linewise = linewise
            anchorRow = owner.row
            anchorColumn = owner.column
            owner._mode = Me
        End Sub

        Public Sub HandleKey(key As ConsoleKey, keyChar As Char)
            If key = ConsoleKey.Escape Then
                ' 選択を解除してノーマルモードへ戻す
                owner._mode = owner.normalState
            Else
                Select Case keyChar
                    Case "h"c
                        owner.MoveCursor(ConsoleKey.LeftArrow)
                    Case "j"c
                        owner.MoveCursor(ConsoleKey.DownArrow)
                    Case "k"c
                        owner.MoveCursor(ConsoleKey.UpArrow)
                    Case "l"c
                        owner.MoveCursor(ConsoleKey.RightArrow)
                    Case "V"c
                        If owner.mode = EditorMode.VisualLine Then
                            owner._mode = owner.normalState
                        End If
                    Case "v"c
                        If owner.mode = EditorMode.VisualCharacter Then
                            owner._mode = owner.normalState
                        End If
                    Case "y"c, "c"c
                        owner.clipboardHandler.CopySelection()
                End Select
            End If
        End Sub

        Friend Sub CopyLinesOrText(value1 As Action, value2 As Action)
            If Me.Mode = EditorMode.VisualLine Then
                value1()
            Else
                value2()
            End If
        End Sub

        Public Function GetBounds() As (FirstRow As Integer, LastRow As Integer, FirstColumn As Integer, LastColumn As Integer)
            Dim row = owner.row
            Dim column = owner.column
            Dim anchorFirst = anchorRow < row OrElse (anchorRow = row AndAlso anchorColumn <= column)
            Return (Math.Min(anchorRow, row), Math.Max(anchorRow, row),
                    If(anchorFirst, anchorColumn, column), If(anchorFirst, column, anchorColumn))
        End Function

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return GetText(If(linewise, TextKey.VisualLineMode, TextKey.VisualCharacterMode))
        End Function

    End Class


    Private NotInheritable Class EditorCommandStatus
        Implements IEditorStatus

        Private ReadOnly owner As Editor
        Private command As String = ""

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public Sub StartInput()
            command = ""
            owner._mode = Me
        End Sub

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return ":" & command
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return EditorMode.Command
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        Public Sub HandleKey(key As ConsoleKey, inputText As String)
            Select Case key
                Case ConsoleKey.Escape
                    owner._mode = owner.normalState
                Case ConsoleKey.Enter
                    owner._mode = owner.normalState
                    ExecuteCommand()
                Case ConsoleKey.Backspace
                    command = owner.RemoveLastInputCharacter(command)
                Case Else
                    If IsValidPromptInput(inputText) Then command &= inputText
            End Select
        End Sub

        Private Sub ExecuteCommand()
            Dim parts = command.Trim().Split({" "c, ChrW(9)}, 2, StringSplitOptions.RemoveEmptyEntries)
            If parts.Length = 0 Then Return

            If parts.Length = 1 Then
                Select Case parts(0)
                    Case "0"
                        owner.row = 0
                        owner.column = 0
                        Return
                    Case "$"
                        owner.row = owner.lines.Count - 1
                        Dim line = owner.GetLine(owner.row)
                        owner.column = PreviousColumn(line, line.Length)
                        Return
                End Select
            End If

            If parts.Length = 1 AndAlso parts(0).All(Function(character) character >= "0"c AndAlso character <= "9"c) Then
                Dim lineNumber As Integer
                If Integer.TryParse(parts(0), lineNumber) AndAlso lineNumber >= 1 AndAlso lineNumber <= owner.lines.Count Then
                    owner.row = lineNumber - 1
                    owner.column = 0
                Else
                    owner.message = FormatText(TextKey.LineNumberOutOfRange, owner.lines.Count)
                End If
                Return
            End If

            Select Case parts(0)
                Case "e"
                    OpenFile(If(parts.Length = 2, parts(1).TrimStart(), String.Empty))
                Case "set"
                    Select Case If(parts.Length = 2, parts(1).TrimStart(), String.Empty)
                        Case "number", "nu"
                            owner.showLineNumbers = True
                        Case "nonumber", "nonu"
                            owner.showLineNumbers = False
                        Case Else
                            owner.message = FormatText(TextKey.UnknownCommand, command)
                    End Select
                Case "admin"
                    If parts.Length <> 1 Then
                        owner.message = GetText(TextKey.UnexpectedArgument)
                    ElseIf owner.editing.IsDirty Then
                        owner.message = GetText(TextKey.AdminUnsavedChanges)
                    Else
                        Dim failure = RestartAsAdministrator(owner.filePath, owner.fileEncoding.CodePage)
                        If failure Is Nothing Then
                            owner.stopped = True
                        Else
                            owner.message = failure
                        End If
                    End If
                Case "help"
                    If parts.Length = 1 Then
                        owner.helpScreen.Reset()
                        owner._mode = owner.helpScreen
                    Else
                        owner.message = GetText(TextKey.UnexpectedArgument)
                    End If
                Case "w", "wq"
                    Dim destination = If(parts.Length = 2, parts(1).TrimStart(), owner.filePath)
                    If String.IsNullOrEmpty(destination) Then
                        owner.message = GetText(TextKey.FilenameRequired)
                        Return
                    End If
                    Try
                        owner.SaveFile(destination)
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
                        owner.message = ex.Message
                        Return
                    End Try
                    owner.filePath = destination
                    owner.editing.MarkSaved()
                    owner.stopped = parts(0) = "wq"
                    owner.message = FormatText(TextKey.Saved, destination)
                Case "q", "q!"
                    If parts.Length <> 1 Then
                        owner.message = GetText(TextKey.UnexpectedArgument)
                    ElseIf owner.editing.IsDirty AndAlso parts(0) = "q" Then
                        owner.message = GetText(TextKey.UnsavedChanges)
                    Else
                        owner.stopped = True
                    End If
                Case Else
                    owner.message = FormatText(TextKey.UnknownCommand, command)
            End Select
        End Sub

        Private Sub OpenFile(arguments As String)
            If owner.editing.IsDirty Then
                owner.message = GetText(TextKey.OpenUnsavedChanges)
                Return
            End If

            Dim encodingName As String = Nothing
            Dim path = arguments
            If arguments.StartsWith("++enc=", StringComparison.Ordinal) Then
                Dim parts = arguments.Split({" "c, ChrW(9)}, 2, StringSplitOptions.RemoveEmptyEntries)
                encodingName = parts(0).Substring("++enc=".Length)
                path = If(parts.Length = 2, parts(1).TrimStart(), String.Empty)
            End If
            If path.Length = 0 OrElse encodingName = String.Empty AndAlso encodingName IsNot Nothing Then
                owner.message = FormatText(TextKey.UnknownCommand, command)
                Return
            End If

            Try
                Dim opened = LoadAsync(path, encodingName).GetAwaiter().GetResult()
                owner.lines = opened.lines
                owner.filePath = opened.filePath
                owner.fileEncoding = opened.fileEncoding
                owner.preamble = opened.preamble
                owner.newline = opened.newline
                owner.row = 0
                owner.column = 0
                owner.top = 0
                owner.left = 0
                owner.search.Reset()
                owner.editing.Reset()
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                      TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
                owner.message = ex.Message
            End Try
        End Sub

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

    Private NotInheritable Class EditorSearchStatus
        Implements IEditorStatus

        Private ReadOnly owner As Editor
        Private input As String = ""
        Private searchTerm As String = ""
        Private needle As Byte() = Array.Empty(Of Byte)()
        Private searchMatches As Dictionary(Of Integer, List(Of Integer))

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property MatchLength As Integer
            Get
                Return searchTerm.Length
            End Get
        End Property

        Public Sub StartInput()
            input = ""
            owner._mode = Me
        End Sub

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorStatus.IsPrompting
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorStatus.Prompt
            Get
                Return "/" & input
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorStatus.Mode
            Get
                Return EditorMode.Search
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorStatus.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorStatus.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        Public Sub HandleKey(key As ConsoleKey, inputText As String)
            Select Case key
                Case ConsoleKey.Escape
                    owner._mode = owner.normalState
                Case ConsoleKey.Enter
                    owner._mode = owner.normalState
                    Find(input)
                Case ConsoleKey.Backspace
                    input = owner.RemoveLastInputCharacter(input)
                Case Else
                    If IsValidPromptInput(inputText) Then input &= inputText
            End Select
        End Sub

        Private Sub Find(term As String)
            If term.Length = 0 Then Return

            Try
                needle = bufferEncoding.GetBytes(term)
            Catch ex As EncoderFallbackException
                needle = Array.Empty(Of Byte)()
            End Try
            searchTerm = term
            InvalidateMatches()
            MoveToMatch(backward:=False)
        End Sub

        Public Sub InvalidateMatches()
            searchMatches = Nothing
        End Sub

        Public Sub Reset()
            searchTerm = ""
            needle = Array.Empty(Of Byte)()
            InvalidateMatches()
        End Sub

        Public Function GetMatches() As Dictionary(Of Integer, List(Of Integer))
            If searchTerm.Length = 0 Then Return Nothing
            If searchMatches IsNot Nothing Then Return searchMatches
            If needle.Length = 0 Then Return New Dictionary(Of Integer, List(Of Integer))

            Dim results As New Dictionary(Of Integer, List(Of Integer))
            For lineIndex = 0 To owner.lines.Count - 1
                Dim line = owner.GetLine(lineIndex)
                Dim match = FindMatch(line, 0)
                If match < 0 Then Continue For

                Dim starts As New List(Of Integer)
                Do
                    starts.Add(match)
                    match = FindMatch(line, match + 1)
                Loop While match >= 0
                results.Add(lineIndex, starts)
            Next
            searchMatches = results
            Return results
        End Function

        Private Function FindMatch(line As Byte(), start As Integer) As Integer
            Dim candidate = Array.IndexOf(line, needle(0), start)
            While candidate >= 0 AndAlso candidate <= line.Length - needle.Length
                Dim offset = 1
                While offset < needle.Length AndAlso line(candidate + offset) = needle(offset)
                    offset += 1
                End While
                If offset = needle.Length Then Return candidate
                candidate = Array.IndexOf(line, needle(0), candidate + 1)
            End While
            Return -1
        End Function

        Public Sub MoveToMatch(backward As Boolean)
            If searchTerm.Length = 0 Then Return

            Dim results = GetMatches()
            If results.Count = 0 Then
                owner.message = FormatText(TextKey.SearchNotFound, searchTerm)
                Return
            End If

            Dim direction = If(backward, -1, 1)
            Dim searchRow = owner.row
            For stepIndex = 0 To owner.lines.Count
                Dim starts As List(Of Integer) = Nothing
                If results.TryGetValue(searchRow, starts) Then
                    Dim matchIndex = If(backward, starts.Count - 1, 0)
                    If stepIndex = 0 Then
                        matchIndex = If(backward, starts.FindLastIndex(Function(start) start < owner.column),
                                        starts.FindIndex(Function(start) start > owner.column))
                    End If
                    If matchIndex >= 0 Then
                        owner.row = searchRow
                        owner.column = starts(matchIndex)
                        Return
                    End If
                End If
                searchRow += direction
                If searchRow < 0 Then searchRow = owner.lines.Count - 1
                If searchRow = owner.lines.Count Then searchRow = 0
            Next
        End Sub

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorStatus.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorStatus.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

End Class
