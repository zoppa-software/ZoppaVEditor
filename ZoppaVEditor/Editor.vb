Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Windows.Forms

Public Class Editor
    Private Enum EditorMode
        Normal
        Insert
        Command
        Search
        Help
        VisualLine
        VisualCharacter
    End Enum

    Private NotInheritable Class EditorSearch
        Private ReadOnly owner As Editor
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

        Public Sub Find(term As String)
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
    End Class

    Private NotInheritable Class EditHistory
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

        Private ReadOnly owner As Editor
        Private ReadOnly undoHistory As New Stack(Of EditState)
        Private ReadOnly redoHistory As New Stack(Of EditState)
        Private revision As Long
        Private savedRevision As Long
        Private nextRevision As Long
        Private insertGroupOpen As Boolean

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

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

        Public Sub BeginChange()
            owner.search.InvalidateMatches()
            If owner.mode = EditorMode.Insert AndAlso insertGroupOpen Then Return

            undoHistory.Push(New EditState(owner.lines, owner.row, owner.column, revision))
            redoHistory.Clear()
            nextRevision += 1
            revision = nextRevision
            insertGroupOpen = owner.mode = EditorMode.Insert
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
        Private ReadOnly owner As Editor
        Private anchorRow As Integer
        Private anchorColumn As Integer

        Public Sub New(owner As Editor)
            Me.owner = owner
        End Sub

        Public ReadOnly Property IsActive As Boolean
            Get
                Return owner.mode = EditorMode.VisualLine OrElse owner.mode = EditorMode.VisualCharacter
            End Get
        End Property

        Public Sub Start(linewise As Boolean)
            anchorRow = owner.row
            anchorColumn = owner.column
            owner.mode = If(linewise, EditorMode.VisualLine, EditorMode.VisualCharacter)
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
                    If owner.mode = EditorMode.VisualLine Then owner.mode = EditorMode.Normal
                Case "v"c
                    If owner.mode = EditorMode.VisualCharacter Then owner.mode = EditorMode.Normal
                Case "y"c, "c"c
                    owner.clipboardHandler.CopySelection()
            End Select
        End Sub

        Public Function GetBounds() As (FirstRow As Integer, LastRow As Integer, FirstColumn As Integer, LastColumn As Integer)
            Dim row = owner.row
            Dim column = owner.column
            Dim anchorFirst = anchorRow < row OrElse (anchorRow = row AndAlso anchorColumn <= column)
            Return (Math.Min(anchorRow, row), Math.Max(anchorRow, row),
                    If(anchorFirst, anchorColumn, column), If(anchorFirst, column, anchorColumn))
        End Function
    End Class

    Private NotInheritable Class ClipboardOperations
        Private ReadOnly owner As Editor
        Private ReadOnly writeClipboard As Action(Of String)
        Private ReadOnly readClipboard As Func(Of String)

        Public Sub New(owner As Editor, writeClipboard As Action(Of String), readClipboard As Func(Of String))
            Me.owner = owner
            Me.writeClipboard = If(writeClipboard, New Action(Of String)(AddressOf Clipboard.SetText))
            Me.readClipboard = If(readClipboard, New Func(Of String)(AddressOf Clipboard.GetText))
        End Sub

        Public Sub CopySelection()
            Dim bounds = owner.visualSelection.GetBounds()
            If owner.mode = EditorMode.VisualLine Then
                CopyLines(bounds.FirstRow, bounds.LastRow)
                Return
            End If

            Using text As New MemoryStream()
                For lineIndex = bounds.FirstRow To bounds.LastRow
                    Dim line = owner.GetLine(lineIndex)
                    Dim start = If(lineIndex = bounds.FirstRow, bounds.FirstColumn, 0)
                    Dim finish = If(lineIndex = bounds.LastRow, NextColumn(line, bounds.LastColumn), line.Length)
                    text.Write(line, start, finish - start)
                    If lineIndex < bounds.LastRow Then text.Write(crlfBytes, 0, crlfBytes.Length)
                Next
                CopyText(bufferEncoding.GetString(text.GetBuffer(), 0, CInt(text.Length)))
            End Using
        End Sub

        Public Sub CopyLines(firstRow As Integer, lastRow As Integer)
            Using text As New MemoryStream()
                For lineIndex = firstRow To lastRow
                    Dim line = owner.GetLine(lineIndex)
                    text.Write(line, 0, line.Length)
                    text.Write(crlfBytes, 0, crlfBytes.Length)
                Next
                CopyText(bufferEncoding.GetString(text.GetBuffer(), 0, CInt(text.Length)))
            End Using
        End Sub

        Private Sub CopyText(text As String)
            If text.Length = 0 Then
                owner.message = GetText(TextKey.NothingToCopy)
                Return
            End If

            Try
                writeClipboard(text)
            Catch ex As Exception When TypeOf ex Is ExternalException OrElse TypeOf ex Is ThreadStateException
                owner.message = GetText(TextKey.ClipboardCopyFailed)
                Return
            End Try
            owner.mode = EditorMode.Normal
            owner.message = GetText(TextKey.Copied)
        End Sub

        Public Sub PasteFromClipboard(afterCursor As Boolean)
            Dim text As String
            Try
                text = readClipboard()
            Catch ex As Exception When TypeOf ex Is ExternalException OrElse TypeOf ex Is ThreadStateException
                owner.message = GetText(TextKey.ClipboardPasteFailed)
                Return
            End Try
            If String.IsNullOrEmpty(text) Then
                owner.message = GetText(TextKey.NothingToPaste)
                Return
            End If

            Dim line = owner.GetLine(owner.row)
            Dim offset = If(afterCursor, NextColumn(line, owner.column), owner.column)
            Dim parts = text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ChrW(10))
            Dim last = parts.Length - 1


            Dim encoded As Byte()()
            Try
                encoded = parts.Select(Function(part) bufferEncoding.GetBytes(part)).ToArray()
            Catch ex As EncoderFallbackException
                owner.message = GetText(TextKey.ClipboardPasteFailed)
                Return
            End Try

            encoded(0) = Slice(line, 0, offset).Concat(encoded(0)).ToArray()
            Dim pastedEnd = encoded(last).Length
            encoded(last) = encoded(last).Concat(Slice(line, offset, line.Length - offset)).ToArray()

            owner.history.BeginChange()
            owner.lines(owner.row) = encoded(0)
            owner.lines.InsertRange(owner.row + 1, encoded.Skip(1))
            owner.row += last
            owner.column = PreviousColumn(encoded(last), pastedEnd)
        End Sub
    End Class

    Private Shared ReadOnly bufferEncoding As New UTF8Encoding(False, True)
    Private Shared ReadOnly crlfBytes As Byte() = {13, 10}
    Private Shared ReadOnly lfBytes As Byte() = {10}
    Private lines As List(Of Byte())
    Private fileEncoding As Encoding
    Private preamble As Byte()
    Private newline As Byte()
    Private filePath As String
    Private row As Integer
    ' The cursor and selection columns are UTF-8 byte offsets.
    Private column As Integer
    Private top As Integer
    Private left As Integer
    Private helpTop As Integer
    Private helpLeft As Integer
    Private showLineNumbers As Boolean
    Private pendingOperator As Char
    Private ReadOnly clipboardHandler As ClipboardOperations
    Private ReadOnly visualSelection As VisualSelectionState
    Private mode As EditorMode
    Private command As String = ""
    Private ReadOnly search As EditorSearch
    Private message As String = ""
    Private ReadOnly history As EditHistory
    Private stopped As Boolean

    Public Sub New(path As String, Optional encodingName As String = Nothing)
        Me.New(path, encodingName, Nothing)
    End Sub

    Friend Sub New(path As String, encodingName As String, writeClipboard As Action(Of String),
                   Optional readClipboard As Func(Of String) = Nothing)
        clipboardHandler = New ClipboardOperations(Me, writeClipboard, readClipboard)
        visualSelection = New VisualSelectionState(Me)
        history = New EditHistory(Me)
        search = New EditorSearch(Me)
        filePath = path
        Dim codePage As Integer
        If encodingName Is Nothing Then
            codePage = Encoding.Default.CodePage
        ElseIf Not Integer.TryParse(encodingName, codePage) Then
            codePage = Encoding.GetEncoding(encodingName).CodePage
        End If
        fileEncoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, New DecoderReplacementFallback(DecodeReplacement))
        Dim bytes = If(path Is Nothing, Array.Empty(Of Byte)(), ReadFile(path))
        Dim signature = fileEncoding.GetPreamble()
        preamble = If(bytes.Length >= signature.Length AndAlso bytes.Take(signature.Length).SequenceEqual(signature),
                      signature, Array.Empty(Of Byte)())
        Dim content = Encoding.Convert(fileEncoding, bufferEncoding, bytes, preamble.Length, bytes.Length - preamble.Length)
        lines = New List(Of Byte())()
        Dim start = 0
        Dim hasCrLf = False
        Dim ending = Array.IndexOf(content, CByte(10))
        While ending >= 0
            Dim length = ending - start
            If length > 0 AndAlso content(ending - 1) = 13 Then
                length -= 1
                hasCrLf = True
            End If
            lines.Add(Slice(content, start, length))
            start = ending + 1
            ending = Array.IndexOf(content, CByte(10), start)
        End While
        newline = If(start > 0 AndAlso Not hasCrLf, lfBytes, crlfBytes)
        lines.Add(Slice(content, start, content.Length - start))
    End Sub

    Private Function GetLine(index As Integer) As Byte()
        Return lines(index)
    End Function

    Public Shared Function LoadAsync(path As String, Optional encodingName As String = Nothing) As Task(Of Editor)
        Return Task.Run(Function() New Editor(path, encodingName))
    End Function

    Public ReadOnly Property Running As Boolean
        Get
            Return Not stopped
        End Get
    End Property

    Public Sub HandleKey(key As ConsoleKeyInfo, Optional inputText As String = Nothing)
        message = ""
        Dim previousOperator = pendingOperator
        pendingOperator = ChrW(0)
        If key.Key = ConsoleKey.Escape Then
            If mode = EditorMode.Insert Then
                column = PreviousColumn(GetLine(row), column)
                history.EndInsertGroup()
            End If
            mode = EditorMode.Normal
        ElseIf mode = EditorMode.Help Then
            Select Case key.Key
                Case ConsoleKey.UpArrow
                    helpTop = Math.Max(0, helpTop - 1)
                Case ConsoleKey.DownArrow
                    helpTop += 1
                Case ConsoleKey.LeftArrow
                    helpLeft = Math.Max(0, helpLeft - 1)
                Case ConsoleKey.RightArrow
                    helpLeft += 1
            End Select
        ElseIf mode = EditorMode.Command OrElse mode = EditorMode.Search Then
            Select Case key.Key
                Case ConsoleKey.Enter
                    Dim searching = mode = EditorMode.Search
                    mode = EditorMode.Normal
                    If searching Then
                        search.Find(command)
                    Else
                        ExecuteCommand()
                    End If
                Case ConsoleKey.Backspace
                    Dim commandBytes = bufferEncoding.GetBytes(command)
                    Dim previous = PreviousColumn(commandBytes, commandBytes.Length)
                    command = command.Substring(0, bufferEncoding.GetCharCount(commandBytes, 0, previous))
                Case Else
                    If inputText IsNot Nothing Then command &= inputText
            End Select
        ElseIf mode = EditorMode.Normal AndAlso key.Key = ConsoleKey.R AndAlso
               key.Modifiers = ConsoleModifiers.Control Then
            history.Redo()
        ElseIf key.Key >= ConsoleKey.LeftArrow AndAlso key.Key <= ConsoleKey.DownArrow Then
            MoveCursor(key.Key)
        ElseIf visualSelection.IsActive Then
            visualSelection.HandleKey(key.KeyChar)
        ElseIf mode = EditorMode.Insert Then
            EditLine(key, inputText)
        Else
            Select Case key.KeyChar
                Case "h"c
                    MoveCursor(ConsoleKey.LeftArrow)
                Case "j"c
                    MoveCursor(ConsoleKey.DownArrow)
                Case "k"c
                    MoveCursor(ConsoleKey.UpArrow)
                Case "l"c
                    MoveCursor(ConsoleKey.RightArrow)
                Case "0"c
                    column = 0
                Case "$"c
                    Dim line = GetLine(row)
                    column = PreviousColumn(line, line.Length)
                Case "i"c, "a"c
                    If key.KeyChar = "a"c Then column = NextColumn(GetLine(row), column)
                    mode = EditorMode.Insert
                Case "I"c
                    column = 0
                    mode = EditorMode.Insert
                Case "u"c
                    history.Undo()
                Case "o"c
                    history.BeginChange()
                    lines.Insert(row + 1, Array.Empty(Of Byte)())
                    row += 1
                    column = 0
                    mode = EditorMode.Insert
                Case "V"c, "v"c
                    visualSelection.Start(linewise:=key.KeyChar = "V"c)
                Case "x"c
                    Dim line = GetLine(row)
                    If column < line.Length Then
                        history.BeginChange()
                        lines(row) = ReplaceBytes(line, column, NextColumn(line, column), Array.Empty(Of Byte)())
                    End If
                Case "d"c, "y"c, "c"c
                    If previousOperator = key.KeyChar Then
                        If key.KeyChar = "d"c Then
                            DeleteCurrentLine()
                        Else
                            clipboardHandler.CopyLines(row, row)
                        End If
                    Else
                        pendingOperator = key.KeyChar
                    End If
                Case "n"c, "N"c
                    search.MoveToMatch(backward:=key.KeyChar = "N"c)
                Case "p"c, "P"c
                    clipboardHandler.PasteFromClipboard(afterCursor:=key.KeyChar = "p"c)
                Case ":"c
                    mode = EditorMode.Command
                    command = ""
                Case "/"c
                    mode = EditorMode.Search
                    command = ""
            End Select
        End If
        If mode = EditorMode.Normal OrElse visualSelection.IsActive Then
            Dim line = GetLine(row)
            column = Math.Min(column, PreviousColumn(line, line.Length))
        End If
    End Sub

    Private Sub DeleteCurrentLine()
        If lines.Count = 1 AndAlso lines(0).Length = 0 Then Return

        history.BeginChange()
        If lines.Count = 1 Then
            lines(0) = Array.Empty(Of Byte)()
        Else
            lines.RemoveAt(row)
            row = Math.Min(row, lines.Count - 1)
        End If
        column = 0
    End Sub

    Private Sub MoveCursor(key As ConsoleKey)
        Select Case key
            Case ConsoleKey.LeftArrow
                column = PreviousColumn(GetLine(row), column)
            Case ConsoleKey.RightArrow
                column = NextColumn(GetLine(row), column)
            Case ConsoleKey.UpArrow, ConsoleKey.DownArrow
                ' Preserve the vertical cursor position used before byte offsets.
                Dim characterOffset = bufferEncoding.GetCharCount(GetLine(row), 0, column)
                row = If(key = ConsoleKey.UpArrow, Math.Max(0, row - 1), Math.Min(lines.Count - 1, row + 1))
                Dim line = GetLine(row)
                column = 0
                While column < line.Length AndAlso characterOffset > 0
                    Dim following = NextColumn(line, column)
                    characterOffset -= If(following - column = 4, 2, 1)
                    If characterOffset < 0 Then Exit While
                    column = following
                End While
        End Select
    End Sub

    Private Sub EditLine(key As ConsoleKeyInfo, inputText As String)
        Select Case key.Key
            Case ConsoleKey.Enter
                Dim line = GetLine(row)
                history.BeginChange()
                lines(row) = Slice(line, 0, column)
                lines.Insert(row + 1, Slice(line, column, line.Length - column))
                row += 1
                column = 0
                history.EndInsertGroup()
            Case ConsoleKey.Backspace
                If row = 0 AndAlso column = 0 Then Return
                Dim line = GetLine(row)
                history.BeginChange()
                If column > 0 Then
                    Dim previous = PreviousColumn(line, column)
                    lines(row) = ReplaceBytes(line, previous, column, Array.Empty(Of Byte)())
                    column = previous
                    If IsWhiteSpace(line, previous) Then history.EndInsertGroup()
                Else
                    Dim precedingLine = GetLine(row - 1)
                    column = precedingLine.Length
                    lines(row - 1) = precedingLine.Concat(line).ToArray()
                    lines.RemoveAt(row)
                    row -= 1
                    history.EndInsertGroup()
                End If
            Case ConsoleKey.Delete
                Dim line = GetLine(row)
                If column < line.Length Then
                    history.BeginChange()
                    lines(row) = ReplaceBytes(line, column, NextColumn(line, column), Array.Empty(Of Byte)())
                    If IsWhiteSpace(line, column) Then history.EndInsertGroup()
                ElseIf row + 1 < lines.Count Then
                    history.BeginChange()
                    lines(row) = line.Concat(GetLine(row + 1)).ToArray()
                    lines.RemoveAt(row + 1)
                    history.EndInsertGroup()
                End If
            Case Else
                If String.IsNullOrEmpty(inputText) Then Return
                Dim start = 0
                For index = 0 To inputText.Length - 1
                    If Not Char.IsWhiteSpace(inputText(index)) Then Continue For
                    InsertText(inputText.Substring(start, index - start + 1))
                    history.EndInsertGroup()
                    start = index + 1
                Next
                If start < inputText.Length Then InsertText(inputText.Substring(start))
        End Select
    End Sub

    Private Sub InsertText(text As String)
        Dim line = GetLine(row)
        history.BeginChange()
        Dim inserted = bufferEncoding.GetBytes(text)
        lines(row) = ReplaceBytes(line, column, column, inserted)
        column += inserted.Length
    End Sub

    Private Sub ExecuteCommand()
        Dim parts = command.Trim().Split({" "c, ChrW(9)}, 2, StringSplitOptions.RemoveEmptyEntries)
        If parts.Length = 0 Then Return

        If parts.Length = 1 Then
            Select Case parts(0)
                Case "0"
                    row = 0
                    column = 0
                    Return
                Case "$"
                    row = lines.Count - 1
                    Dim line = GetLine(row)
                    column = PreviousColumn(line, line.Length)
                    Return
            End Select
        End If

        If parts.Length = 1 AndAlso parts(0).All(Function(character) character >= "0"c AndAlso character <= "9"c) Then
            Dim lineNumber As Integer
            If Integer.TryParse(parts(0), lineNumber) AndAlso lineNumber >= 1 AndAlso lineNumber <= lines.Count Then
                row = lineNumber - 1
                column = 0
            Else
                message = FormatText(TextKey.LineNumberOutOfRange, lines.Count)
            End If
            Return
        End If

        Select Case parts(0)
            Case "e"
                OpenFile(If(parts.Length = 2, parts(1).TrimStart(), String.Empty))
            Case "set"
                Select Case If(parts.Length = 2, parts(1).TrimStart(), String.Empty)
                    Case "number", "nu"
                        showLineNumbers = True
                    Case "nonumber", "nonu"
                        showLineNumbers = False
                    Case Else
                        message = FormatText(TextKey.UnknownCommand, command)
                End Select
            Case "admin"
                If parts.Length <> 1 Then
                    message = GetText(TextKey.UnexpectedArgument)
                ElseIf history.IsDirty Then
                    message = GetText(TextKey.AdminUnsavedChanges)
                Else
                    Dim failure = RestartAsAdministrator(filePath, fileEncoding.CodePage)
                    If failure Is Nothing Then
                        stopped = True
                    Else
                        message = failure
                    End If
                End If
            Case "help"
                If parts.Length = 1 Then
                    helpTop = 0
                    helpLeft = 0
                    mode = EditorMode.Help
                Else
                    message = GetText(TextKey.UnexpectedArgument)
                End If
            Case "w", "wq"
                Dim destination = If(parts.Length = 2, parts(1).TrimStart(), filePath)
                If String.IsNullOrEmpty(destination) Then
                    message = GetText(TextKey.FilenameRequired)
                    Return
                End If
                Try
                    SaveFile(destination)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
                    message = ex.Message
                    Return
                End Try
                filePath = destination
                history.MarkSaved()
                stopped = parts(0) = "wq"
                message = FormatText(TextKey.Saved, destination)
            Case "q", "q!"
                If parts.Length <> 1 Then
                    message = GetText(TextKey.UnexpectedArgument)
                ElseIf history.IsDirty AndAlso parts(0) = "q" Then
                    message = GetText(TextKey.UnsavedChanges)
                Else
                    stopped = True
                End If
            Case Else
                message = FormatText(TextKey.UnknownCommand, command)
        End Select
    End Sub

    Private Sub OpenFile(arguments As String)
        If history.IsDirty Then
            message = GetText(TextKey.OpenUnsavedChanges)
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
            message = FormatText(TextKey.UnknownCommand, command)
            Return
        End If

        Try
            Dim opened = LoadAsync(path, encodingName).GetAwaiter().GetResult()
            lines = opened.lines
            filePath = opened.filePath
            fileEncoding = opened.fileEncoding
            preamble = opened.preamble
            newline = opened.newline
            row = 0
            column = 0
            top = 0
            left = 0
            search.Reset()
            history.Reset()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                  TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            message = ex.Message
        End Try
    End Sub

    Private Sub SaveFile(destination As String)
        Dim bytes As Byte()
        Using content As New MemoryStream()
            For index = 0 To lines.Count - 1
                If index > 0 Then content.Write(newline, 0, newline.Length)
                Dim line = GetLine(index)
                content.Write(line, 0, line.Length)
            Next
            bytes = Encoding.Convert(bufferEncoding, fileEncoding, content.GetBuffer(), 0, CInt(content.Length))
        End Using
        Using stream As New FileStream(destination, FileMode.Create, FileAccess.Write)
            stream.Write(preamble, 0, preamble.Length)
            stream.Write(bytes, 0, bytes.Length)
        End Using
    End Sub

    Public Function Render(width As Integer, height As Integer) As String
        If mode = EditorMode.Help Then Return RenderHelp(width, height)

        Dim escape = ChrW(27) & "["
        Dim usableWidth = Math.Max(1, width - 1)
        Dim numberWidth = If(showLineNumbers, LineNumberText(lines.Count).Length, 0)
        Dim gutterWidth = If(numberWidth > 0 AndAlso numberWidth + 1 < usableWidth, numberWidth + 1, 0)
        Dim textWidth = usableWidth - gutterWidth
        Dim rows = height - 1
        Dim currentBytes = GetLine(row)
        Dim currentLine = bufferEncoding.GetString(currentBytes)
        Dim currentOffset = bufferEncoding.GetCharCount(currentBytes, 0, column)
        Dim matches = search.GetMatches()
        Dim prompting = mode = EditorMode.Command OrElse mode = EditorMode.Search
        Dim selection = visualSelection.GetBounds()
        Dim cursor = DisplayWidth(currentLine.Substring(0, currentOffset))
        top = Math.Min(row, Math.Max(top, row - rows + 1))
        left = Math.Min(cursor, Math.Max(left, cursor - textWidth + 1))

        Dim screen As New StringBuilder(escape & "?25l")
        For index = 0 To rows - 1
            Dim lineIndex = index + top
            screen.Append(escape & (index + 1) & ";1H")
            If lineIndex >= lines.Count Then
                If left = 0 Then screen.Append(escape & "34m~" & escape & "39m")
            Else
                If gutterWidth > 0 Then
                    screen.Append(escape & "33m").Append(LineNumberText(lineIndex + 1).PadLeft(numberWidth))
                    screen.Append(escape & "39m").Append(" "c)
                End If
                Dim lineBytes = If(lineIndex = row, currentBytes, GetLine(lineIndex))
                Dim line = If(lineIndex = row, currentLine, bufferEncoding.GetString(lineBytes))
                Dim inSelectedRows = lineIndex >= selection.FirstRow AndAlso lineIndex <= selection.LastRow
                If mode = EditorMode.VisualLine AndAlso inSelectedRows Then
                    Dim selectedText = Clip(line, left, textWidth)
                    screen.Append(escape & "7m").Append(selectedText)
                    screen.Append(" "c, textWidth - DisplayWidth(selectedText))
                    screen.Append(escape & "27m")
                Else
                    Dim starts As List(Of Integer) = Nothing
                    Dim byteStarts As List(Of Integer) = Nothing
                    If matches IsNot Nothing AndAlso matches.TryGetValue(lineIndex, byteStarts) Then
                        starts = New List(Of Integer)(byteStarts.Count)
                        Dim previousByte = 0
                        Dim charOffset = 0
                        For Each byteStart In byteStarts
                            charOffset += bufferEncoding.GetCharCount(lineBytes, previousByte, byteStart - previousByte)
                            starts.Add(charOffset)
                            previousByte = byteStart
                        Next
                    End If
                    Dim cursorOffset = If(Not prompting AndAlso lineIndex = row, currentOffset, -1)
                    Dim charStart = 0
                    Dim charEnd = 0
                    If mode = EditorMode.VisualCharacter AndAlso inSelectedRows Then
                        charStart = If(lineIndex = selection.FirstRow, bufferEncoding.GetCharCount(lineBytes, 0, selection.FirstColumn), 0)
                        If lineIndex < selection.LastRow OrElse line.Length = 0 Then
                            line &= " "
                            charEnd = line.Length
                        Else
                            charEnd = bufferEncoding.GetCharCount(lineBytes, 0, NextColumn(lineBytes, selection.LastColumn))
                        End If
                    End If
                    screen.Append(Clip(line, left, textWidth, starts, search.MatchLength, cursorOffset, charStart, charEnd))
                End If
            End If
            screen.Append(escape & "K")
        Next
        Dim status = message
        Dim cursorRow = row - top + 1
        Dim cursorColumn = gutterWidth + cursor - left + 1
        Dim statusStart = 0
        If prompting Then
            status = If(mode = EditorMode.Search, "/", ":") & command
            Dim length = DisplayWidth(status)
            statusStart = Math.Max(0, length - usableWidth + 1)
            cursorRow = height
            cursorColumn = length - statusStart + 1
        ElseIf status.Length = 0 Then
            Dim statusLabel As String
            Select Case mode
                Case EditorMode.Insert
                    statusLabel = GetText(TextKey.InsertMode)
                Case EditorMode.VisualLine
                    statusLabel = GetText(TextKey.VisualLineMode)
                Case EditorMode.VisualCharacter
                    statusLabel = GetText(TextKey.VisualCharacterMode)
                Case Else
                    statusLabel = FormatText(TextKey.CursorPosition, row + 1, lines.Count, cursor + 1)
            End Select
            Dim filename = If(filePath, GetText(TextKey.NoFilename))
            Dim marker = If(history.IsDirty, GetText(TextKey.ModifiedMarker), String.Empty)
            status = FormatText(TextKey.StatusLine, statusLabel, filename, marker)
        End If
        screen.Append(escape & height & ";1H" & Clip(status, statusStart, usableWidth) & escape & "K")
        screen.Append(escape & cursorRow & ";" & cursorColumn & "H" & escape & "?25h")
        Return screen.ToString()
    End Function

    Private Function RenderHelp(width As Integer, height As Integer) As String
        Dim escape = ChrW(27) & "["
        Dim usableWidth = Math.Max(1, width - 1)
        Dim visibleRows = height - 1
        Dim helpLines = GetText(TextKey.HelpContent).Split(ChrW(10))
        helpTop = Math.Min(helpTop, Math.Max(0, helpLines.Length - visibleRows))
        helpLeft = Math.Min(helpLeft, Math.Max(0, helpLines.Max(AddressOf DisplayWidth) - usableWidth))

        Dim screen As New StringBuilder(escape & "?25l")
        For index = 0 To visibleRows - 1
            Dim line = If(index + helpTop < helpLines.Length, helpLines(index + helpTop), String.Empty)
            screen.Append(escape & (index + 1) & ";1H" & Clip(line, helpLeft, usableWidth) & escape & "K")
        Next
        screen.Append(escape & height & ";1H" & Clip(GetText(TextKey.HelpFooter), 0, usableWidth) & escape & "K")
        Return screen.ToString()
    End Function

End Class
