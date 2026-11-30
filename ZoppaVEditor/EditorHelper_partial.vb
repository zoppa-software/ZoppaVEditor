Option Strict On
Option Explicit On
Imports System.IO
Imports System.Text

Partial Public Class Editor

    ''' <summary>
    ''' エディターの入力モードを表します。
    ''' </summary>
    Private Enum EditorMode
        ''' <summary>
        ''' 通常モードです。
        ''' </summary>
        Normal
        ''' <summary>
        ''' 挿入モードです。
        ''' </summary>
        Insert
        ''' <summary>
        ''' コマンド入力モードです。
        ''' </summary>
        Command
        ''' <summary>
        ''' 検索モードです。
        ''' </summary>
        Search
        ''' <summary>
        ''' ヘルプ表示モードです。
        ''' </summary>
        Help
        ''' <summary>
        ''' 行選択のビジュアルモードです。
        ''' </summary>
        VisualLine
        ''' <summary>
        ''' 文字選択のビジュアルモードです。
        ''' </summary>
        VisualCharacter
    End Enum

    Private Interface IEditorMode

        ReadOnly Property Mode As EditorMode

        ReadOnly Property IsPrompting As Boolean

        ReadOnly Property Prompt As String

        ReadOnly Property IsEndOfLine As Boolean

        ReadOnly Property IsSelectionActive As Boolean

        Function Render(width As Integer, height As Integer) As String

        Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String

    End Interface

    Private NotInheritable Class EditorNormal
        Implements IEditorMode

        Private ReadOnly owner As Editor

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return EditorMode.Normal
            End Get
        End Property

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return ""
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

    Private NotInheritable Class HelpView
        Implements IEditorMode

        Private top As Integer
        Private left As Integer

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return EditorMode.Help
            End Get
        End Property

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return ""
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
            Get
                Return False
            End Get
        End Property

        Public Sub Reset()
            top = 0
            left = 0
        End Sub

        Public Sub HandleKey(key As ConsoleKey)
            Select Case key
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

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Dim escape = ChrW(27) & "["
            Dim usableWidth = Math.Max(1, width - 1)
            Dim visibleRows = height - 1
            Dim helpLines = GetText(TextKey.HelpContent).Split(ChrW(10))
            top = Math.Min(top, Math.Max(0, helpLines.Length - visibleRows))
            left = Math.Min(left, Math.Max(0, helpLines.Max(AddressOf DisplayWidth) - usableWidth))

            Dim screen As New StringBuilder(escape & "?25l")
            For index = 0 To visibleRows - 1
                Dim line = If(index + top < helpLines.Length, helpLines(index + top), String.Empty)
                screen.Append(escape & (index + 1) & ";1H" & Clip(line, left, usableWidth) & escape & "K")
            Next
            screen.Append(escape & height & ";1H" & Clip(GetText(TextKey.HelpFooter), 0, usableWidth) & escape & "K")
            Return screen.ToString()
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

    Private NotInheritable Class EditOperations
        Implements IEditorMode

        Private ReadOnly owner As Editor

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return EditorMode.Insert
            End Get
        End Property

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return ""
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
            Get
                Return False
            End Get
        End Property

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

        Public Sub EndInsert()
            owner.column = PreviousColumn(owner.GetLine(owner.row), owner.column)
            owner.editing.EndInsertGroup()
            owner._mode = owner.normalState
        End Sub

        Public Sub DeleteCharacter()
            Dim line = owner.GetLine(owner.row)
            If owner.column >= line.Length Then Return

            owner.editing.BeginChange()
            owner.lines(owner.row) = ReplaceBytes(line, owner.column, NextColumn(line, owner.column), Array.Empty(Of Byte)())
        End Sub

        Public Sub DeleteCurrentLine()
            If owner.lines.Count = 1 AndAlso owner.lines(0).Length = 0 Then Return

            owner.editing.BeginChange()
            If owner.lines.Count = 1 Then
                owner.lines(0) = Array.Empty(Of Byte)()
            Else
                owner.lines.RemoveAt(owner.row)
                owner.row = Math.Min(owner.row, owner.lines.Count - 1)
            End If
            owner.column = 0
        End Sub

        Public Sub HandleKey(key As ConsoleKey, inputText As String)
            Select Case key
                Case ConsoleKey.Enter
                    Dim line = owner.GetLine(owner.row)
                    owner.editing.BeginChange()
                    owner.lines(owner.row) = Slice(line, 0, owner.column)
                    owner.lines.Insert(owner.row + 1, Slice(line, owner.column, line.Length - owner.column))
                    owner.row += 1
                    owner.column = 0
                    owner.editing.EndInsertGroup()
                Case ConsoleKey.Backspace
                    If owner.row = 0 AndAlso owner.column = 0 Then Return
                    Dim line = owner.GetLine(owner.row)
                    owner.editing.BeginChange()
                    If owner.column > 0 Then
                        Dim previous = PreviousColumn(line, owner.column)
                        owner.lines(owner.row) = ReplaceBytes(line, previous, owner.column, Array.Empty(Of Byte)())
                        owner.column = previous
                        If IsWhiteSpace(line, previous) Then owner.editing.EndInsertGroup()
                    Else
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
                        owner.editing.BeginChange()
                        owner.lines(owner.row) = ReplaceBytes(line, owner.column, NextColumn(line, owner.column), Array.Empty(Of Byte)())
                        If IsWhiteSpace(line, owner.column) Then owner.editing.EndInsertGroup()
                    ElseIf owner.row + 1 < owner.lines.Count Then
                        owner.editing.BeginChange()
                        owner.lines(owner.row) = line.Concat(owner.GetLine(owner.row + 1)).ToArray()
                        owner.lines.RemoveAt(owner.row + 1)
                        owner.editing.EndInsertGroup()
                    End If
                Case Else
                    If String.IsNullOrEmpty(inputText) Then Return
                    InsertInput(bufferEncoding.GetBytes(inputText))
            End Select
        End Sub

        Private Sub InsertInput(bytes As Byte())
            Dim start = 0
            Dim index = 0
            While index < bytes.Length
                Dim following = NextColumn(bytes, index)
                If IsWhiteSpace(bytes, index) Then
                    InsertText(Slice(bytes, start, following - start))
                    owner.editing.EndInsertGroup()
                    start = following
                End If
                index = following
            End While
            If start = 0 Then
                InsertText(bytes)
            ElseIf start < bytes.Length Then
                InsertText(Slice(bytes, start, bytes.Length - start))
            End If
        End Sub

        Private Sub InsertText(inserted As Byte())
            Dim line = owner.GetLine(owner.row)
            owner.editing.BeginChange()
            owner.lines(owner.row) = ReplaceBytes(line, owner.column, owner.column, inserted)
            owner.column += inserted.Length
        End Sub

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return GetText(TextKey.InsertMode)
        End Function
        'End Class

        'Private NotInheritable Class EditHistory
        Private NotInheritable Class EditState
            Public ReadOnly Lines As List(Of Byte())
            Public ReadOnly Row As Integer
            Public ReadOnly Column As Integer
            Public ReadOnly Revision As Long

            Public Sub New(lines As List(Of Byte()), row As Integer, column As Integer, revision As Long)
                Me.Lines = New List(Of Byte())(lines)
                Me.Row = row
                Me.Column = column
                Me.Revision = revision
            End Sub
        End Class

        'Private ReadOnly owner As Editor
        Private ReadOnly undoHistory As New Stack(Of EditState)
        Private ReadOnly redoHistory As New Stack(Of EditState)
        Private revision As Long
        Private savedRevision As Long
        Private nextRevision As Long
        Private insertGroupOpen As Boolean

        'Public Sub New(owner As Editor)
        '    Me.owner = owner
        'End Sub

        Public Sub Undo()
            RestoreEdit(undoHistory, redoHistory, TextKey.NothingToUndo)
        End Sub

        Public Sub Redo()
            RestoreEdit(redoHistory, undoHistory, TextKey.NothingToRedo)
        End Sub

        Public Sub EndInsertGroup()
            insertGroupOpen = False
        End Sub

        Public Sub MarkSaved()
            savedRevision = revision
        End Sub

        Public Sub Reset()
            undoHistory.Clear()
            redoHistory.Clear()
            revision = 0
            savedRevision = 0
            nextRevision = 0
        End Sub

        Public ReadOnly Property IsDirty As Boolean
            Get
                Return revision <> savedRevision
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public Sub BeginChange()
            owner.search.InvalidateMatches()
            If owner.mode = EditorMode.Insert AndAlso insertGroupOpen Then
                Return
            Else
                undoHistory.Push(New EditState(owner.lines, owner.row, owner.column, revision))
                redoHistory.Clear()
                nextRevision += 1
                revision = nextRevision
                insertGroupOpen = (owner.mode = EditorMode.Insert)
            End If
        End Sub

        Private Sub RestoreEdit(source As Stack(Of EditState), destination As Stack(Of EditState), emptyMessage As TextKey)
            If source.Count = 0 Then
                owner.message = GetText(emptyMessage)
                Return
            End If

            destination.Push(New EditState(owner.lines, owner.row, owner.column, revision))
            Dim state = source.Pop()
            owner.lines = state.Lines
            owner.row = state.Row
            owner.column = state.Column
            revision = state.Revision
            owner.search.InvalidateMatches()
        End Sub

    End Class

    Private NotInheritable Class VisualSelectionState
        Implements IEditorMode

        Private ReadOnly owner As Editor
        Private anchorRow As Integer
        Private anchorColumn As Integer
        Private linewise As Boolean

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return If(linewise, EditorMode.VisualLine, EditorMode.VisualCharacter)
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return ""
            End Get
        End Property

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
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

        Public Sub HandleKey(keyChar As Char)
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

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return GetText(If(linewise, TextKey.VisualLineMode, TextKey.VisualCharacterMode))
        End Function

    End Class


    Private NotInheritable Class EditorCommands
        Implements IEditorMode

        Private ReadOnly owner As Editor
        Private command As String = ""

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public Sub StartInput()
            command = ""
            owner._mode = Me
        End Sub

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return ":" & command
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return EditorMode.Command
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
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
                    If inputText IsNot Nothing Then command &= inputText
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

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

    Private NotInheritable Class EditorSearch
        Implements IEditorMode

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

        Public ReadOnly Property IsPrompting As Boolean Implements IEditorMode.IsPrompting
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Prompt As String Implements IEditorMode.Prompt
            Get
                Return "/" & input
            End Get
        End Property

        Public ReadOnly Property Mode As EditorMode Implements IEditorMode.Mode
            Get
                Return EditorMode.Search
            End Get
        End Property

        Public ReadOnly Property IsEndOfLine As Boolean Implements IEditorMode.IsEndOfLine
            Get
                Return False
            End Get
        End Property

        Public ReadOnly Property IsSelectionActive As Boolean Implements IEditorMode.IsSelectionActive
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
                    If inputText IsNot Nothing Then input &= inputText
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

        Public Function Render(width As Integer, height As Integer) As String Implements IEditorMode.Render
            Return Me.owner.EditorRender(width, height)
        End Function

        Public Function GetStatusLabel(row As Long, lineCount As Integer, cursor As Integer) As String Implements IEditorMode.GetStatusLabel
            Return FormatText(TextKey.CursorPosition, row + 1, lineCount, cursor + 1)
        End Function
    End Class

End Class
