Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class Editor
    Private Enum EditorMode
        Normal
        Insert
        Command
        Search
        Help
        History
        VisualLine
        VisualCharacter
    End Enum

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

    Private Shared ReadOnly bufferEncoding As New UTF8Encoding(False, True)
    Private lines As List(Of Byte())
    Private fileEncoding As Encoding
    Private preamble As Byte()
    Private newline As String
    Private filePath As String
    Private row As Integer
    Private column As Integer
    Private top As Integer
    Private left As Integer
    Private helpTop As Integer
    Private helpLeft As Integer
    Private showLineNumbers As Boolean
    Private pendingOperator As Char
    Private ReadOnly writeClipboard As Action(Of String)
    Private ReadOnly readClipboard As Func(Of String)
    Private selectionAnchorRow As Integer
    Private selectionAnchorColumn As Integer
    Private mode As EditorMode
    Private command As String = ""
    Private searchTerm As String = ""
    Private searchMatches As Dictionary(Of Integer, List(Of Integer))
    Private message As String = ""
    Private ReadOnly undoHistory As New Stack(Of EditState)
    Private ReadOnly redoHistory As New Stack(Of EditState)
    Private revision As Long
    Private savedRevision As Long
    Private nextRevision As Long
    Private insertGroupOpen As Boolean
    Private stopped As Boolean

    Private ReadOnly Property Dirty As Boolean
        Get
            Return revision <> savedRevision
        End Get
    End Property

    Public Sub New(path As String, Optional encodingName As String = Nothing)
        Me.New(path, encodingName, AddressOf Clipboard.SetText)
    End Sub

    Friend Sub New(path As String, encodingName As String, writeClipboard As Action(Of String),
                   Optional readClipboard As Func(Of String) = Nothing)
        Me.writeClipboard = If(writeClipboard, New Action(Of String)(AddressOf Clipboard.SetText))
        Me.readClipboard = If(readClipboard, New Func(Of String)(AddressOf Clipboard.GetText))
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
        Dim content = fileEncoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length)
        newline = If(content.Contains(vbLf) AndAlso Not content.Contains(vbCrLf), vbLf, vbCrLf)
        lines = content.Replace(vbCrLf, vbLf).Split(ChrW(10)).
            Select(Function(line) bufferEncoding.GetBytes(line)).ToList()
    End Sub

    Private Function GetLine(index As Integer) As String
        Return bufferEncoding.GetString(lines(index))
    End Function

    Public Shared Function LoadAsync(path As String, Optional encodingName As String = Nothing) As Task(Of Editor)
        Return Task.Run(Function() New Editor(path, encodingName))
    End Function

    Private Shared Function ReadFile(path As String) As Byte()
        Try
            Return File.ReadAllBytes(path)
        Catch ex As FileNotFoundException
            Return Array.Empty(Of Byte)()
        End Try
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
                insertGroupOpen = False
            End If
            mode = EditorMode.Normal
        ElseIf mode = EditorMode.History Then
            If key.KeyChar = "u"c Then
                RestoreEdit(undoHistory, redoHistory, TextKey.NothingToUndo)
            ElseIf key.Key = ConsoleKey.R AndAlso key.Modifiers = ConsoleModifiers.Control Then
                RestoreEdit(redoHistory, undoHistory, TextKey.NothingToRedo)
            End If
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
                        If command.Length > 0 Then
                            searchTerm = command
                            searchMatches = Nothing
                            MoveToSearchMatch(backward:=False)
                        End If
                    Else
                        ExecuteCommand()
                    End If
                Case ConsoleKey.Backspace
                    command = command.Substring(0, PreviousColumn(command, command.Length))
                Case Else
                    If inputText IsNot Nothing Then command &= inputText
            End Select
        ElseIf key.Key >= ConsoleKey.LeftArrow AndAlso key.Key <= ConsoleKey.DownArrow Then
            MoveCursor(key.Key)
        ElseIf mode = EditorMode.VisualLine OrElse mode = EditorMode.VisualCharacter Then
            Select Case key.KeyChar
                Case "h"c
                    MoveCursor(ConsoleKey.LeftArrow)
                Case "j"c
                    MoveCursor(ConsoleKey.DownArrow)
                Case "k"c
                    MoveCursor(ConsoleKey.UpArrow)
                Case "l"c
                    MoveCursor(ConsoleKey.RightArrow)
                Case "V"c
                    If mode = EditorMode.VisualLine Then mode = EditorMode.Normal
                Case "v"c
                    If mode = EditorMode.VisualCharacter Then mode = EditorMode.Normal
                Case "y"c, "c"c
                    CopySelection()
            End Select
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
                Case "V"c
                    selectionAnchorRow = row
                    mode = EditorMode.VisualLine
                Case "v"c
                    selectionAnchorRow = row
                    selectionAnchorColumn = column
                    mode = EditorMode.VisualCharacter
                Case "x"c
                    Dim line = GetLine(row)
                    If column < line.Length Then
                        BeginChange()
                        lines(row) = bufferEncoding.GetBytes(line.Remove(column, NextColumn(line, column) - column))
                    End If
                Case "d"c, "y"c, "c"c
                    If previousOperator = key.KeyChar Then
                        If key.KeyChar = "d"c Then
                            DeleteCurrentLine()
                        Else
                            CopyLines(row, row)
                        End If
                    Else
                        pendingOperator = key.KeyChar
                    End If
                Case "n"c, "N"c
                    MoveToSearchMatch(backward:=key.KeyChar = "N"c)
                Case "p"c, "P"c
                    PasteFromClipboard(afterCursor:=key.KeyChar = "p"c)
                Case ":"c
                    mode = EditorMode.Command
                    command = ""
                Case "/"c
                    mode = EditorMode.Search
                    command = ""
            End Select
        End If
        If mode = EditorMode.Normal OrElse mode = EditorMode.History OrElse
           mode = EditorMode.VisualLine OrElse mode = EditorMode.VisualCharacter Then
            Dim line = GetLine(row)
            column = Math.Min(column, PreviousColumn(line, line.Length))
        End If
    End Sub

    Private Function GetSelectionBounds() As (FirstRow As Integer, LastRow As Integer, FirstColumn As Integer, LastColumn As Integer)
        Dim anchorFirst = selectionAnchorRow < row OrElse (selectionAnchorRow = row AndAlso selectionAnchorColumn <= column)
        Return (Math.Min(selectionAnchorRow, row), Math.Max(selectionAnchorRow, row),
                If(anchorFirst, selectionAnchorColumn, column), If(anchorFirst, column, selectionAnchorColumn))
    End Function

    Private Sub CopySelection()
        Dim bounds = GetSelectionBounds()
        If mode = EditorMode.VisualLine Then
            CopyLines(bounds.FirstRow, bounds.LastRow)
            Return
        End If

        Dim text As New StringBuilder()
        For lineIndex = bounds.FirstRow To bounds.LastRow
            Dim line = GetLine(lineIndex)
            Dim start = If(lineIndex = bounds.FirstRow, bounds.FirstColumn, 0)
            Dim finish = If(lineIndex = bounds.LastRow, NextColumn(line, bounds.LastColumn), line.Length)
            text.Append(line, start, finish - start)
            If lineIndex < bounds.LastRow Then text.Append(vbCrLf)
        Next
        CopyText(text.ToString())
    End Sub

    Private Sub CopyLines(firstRow As Integer, lastRow As Integer)
        Dim text As New StringBuilder()
        For lineIndex = firstRow To lastRow
            text.Append(GetLine(lineIndex)).Append(vbCrLf)
        Next
        CopyText(text.ToString())
    End Sub

    Private Sub CopyText(text As String)
        If text.Length = 0 Then
            message = GetText(TextKey.NothingToCopy)
            Return
        End If

        Try
            writeClipboard(text)
        Catch ex As Exception When TypeOf ex Is ExternalException OrElse TypeOf ex Is ThreadStateException
            message = GetText(TextKey.ClipboardCopyFailed)
            Return
        End Try
        mode = EditorMode.Normal
        message = GetText(TextKey.Copied)
    End Sub

    Private Sub PasteFromClipboard(afterCursor As Boolean)
        Dim text As String
        Try
            text = readClipboard()
        Catch ex As Exception When TypeOf ex Is ExternalException OrElse TypeOf ex Is ThreadStateException
            message = GetText(TextKey.ClipboardPasteFailed)
            Return
        End Try
        If String.IsNullOrEmpty(text) Then
            message = GetText(TextKey.NothingToPaste)
            Return
        End If

        Dim line = GetLine(row)
        Dim offset = If(afterCursor, NextColumn(line, column), column)
        Dim parts = text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ChrW(10))
        Dim last = parts.Length - 1
        parts(0) = line.Substring(0, offset) & parts(0)
        Dim pastedEnd = parts(last).Length
        parts(last) &= line.Substring(offset)

        Dim encoded As Byte()()
        Try
            encoded = parts.Select(Function(part) bufferEncoding.GetBytes(part)).ToArray()
        Catch ex As EncoderFallbackException
            message = GetText(TextKey.ClipboardPasteFailed)
            Return
        End Try

        BeginChange()
        lines(row) = encoded(0)
        lines.InsertRange(row + 1, encoded.Skip(1))
        row += last
        column = PreviousColumn(parts(last), pastedEnd)
    End Sub

    Private Sub DeleteCurrentLine()
        If lines.Count = 1 AndAlso lines(0).Length = 0 Then Return

        BeginChange()
        If lines.Count = 1 Then
            lines(0) = Array.Empty(Of Byte)()
        Else
            lines.RemoveAt(row)
            row = Math.Min(row, lines.Count - 1)
        End If
        column = 0
    End Sub

    Private Function GetSearchMatches() As Dictionary(Of Integer, List(Of Integer))
        If searchMatches IsNot Nothing Then Return searchMatches

        Dim results As New Dictionary(Of Integer, List(Of Integer))
        For lineIndex = 0 To lines.Count - 1
            Dim line = GetLine(lineIndex)
            Dim match = line.IndexOf(searchTerm, StringComparison.Ordinal)
            If match < 0 Then Continue For

            Dim starts As New List(Of Integer)
            Do
                starts.Add(match)
                match = line.IndexOf(searchTerm, NextColumn(line, match), StringComparison.Ordinal)
            Loop While match >= 0
            results.Add(lineIndex, starts)
        Next
        searchMatches = results
        Return results
    End Function

    Private Sub MoveToSearchMatch(backward As Boolean)
        If searchTerm.Length = 0 Then Return

        Dim results = GetSearchMatches()
        If results.Count = 0 Then
            message = FormatText(TextKey.SearchNotFound, searchTerm)
            Return
        End If

        Dim direction = If(backward, -1, 1)
        Dim searchRow = row
        For stepIndex = 0 To lines.Count
            Dim starts As List(Of Integer) = Nothing
            If results.TryGetValue(searchRow, starts) Then
                Dim matchIndex = If(backward, starts.Count - 1, 0)
                If stepIndex = 0 Then
                    matchIndex = If(backward, starts.FindLastIndex(Function(start) start < column),
                                    starts.FindIndex(Function(start) start > column))
                End If
                If matchIndex >= 0 Then
                    row = searchRow
                    column = starts(matchIndex)
                    Return
                End If
            End If
            searchRow += direction
            If searchRow < 0 Then searchRow = lines.Count - 1
            If searchRow = lines.Count Then searchRow = 0
        Next
    End Sub

    Private Sub MoveCursor(key As ConsoleKey)
        Select Case key
            Case ConsoleKey.LeftArrow
                column = PreviousColumn(GetLine(row), column)
            Case ConsoleKey.RightArrow
                column = NextColumn(GetLine(row), column)
            Case ConsoleKey.UpArrow
                row = Math.Max(0, row - 1)
            Case ConsoleKey.DownArrow
                row = Math.Min(lines.Count - 1, row + 1)
        End Select
        Dim line = GetLine(row)
        column = Math.Min(column, line.Length)
        If column < line.Length AndAlso Char.IsLowSurrogate(line(column)) Then column -= 1
    End Sub

    Private Shared Function PreviousColumn(line As String, index As Integer) As Integer
        If index = 0 Then Return 0
        Return index - If(Char.IsLowSurrogate(line(index - 1)), 2, 1)
    End Function

    Private Shared Function NextColumn(line As String, index As Integer) As Integer
        If index = line.Length Then Return index
        Return index + If(Char.IsHighSurrogate(line(index)), 2, 1)
    End Function

    Private Sub EditLine(key As ConsoleKeyInfo, inputText As String)
        Select Case key.Key
            Case ConsoleKey.Enter
                Dim line = GetLine(row)
                BeginChange()
                lines(row) = bufferEncoding.GetBytes(line.Substring(0, column))
                lines.Insert(row + 1, bufferEncoding.GetBytes(line.Substring(column)))
                row += 1
                column = 0
                insertGroupOpen = False
            Case ConsoleKey.Backspace
                If row = 0 AndAlso column = 0 Then Return
                Dim line = GetLine(row)
                BeginChange()
                If column > 0 Then
                    Dim previous = PreviousColumn(line, column)
                    lines(row) = bufferEncoding.GetBytes(line.Remove(previous, column - previous))
                    column = previous
                    If Char.IsWhiteSpace(line(previous)) Then insertGroupOpen = False
                Else
                    Dim precedingLine = GetLine(row - 1)
                    column = precedingLine.Length
                    lines(row - 1) = bufferEncoding.GetBytes(precedingLine & line)
                    lines.RemoveAt(row)
                    row -= 1
                    insertGroupOpen = False
                End If
            Case ConsoleKey.Delete
                Dim line = GetLine(row)
                If column < line.Length Then
                    BeginChange()
                    lines(row) = bufferEncoding.GetBytes(line.Remove(column, NextColumn(line, column) - column))
                    If Char.IsWhiteSpace(line(column)) Then insertGroupOpen = False
                ElseIf row + 1 < lines.Count Then
                    BeginChange()
                    lines(row) = bufferEncoding.GetBytes(line & GetLine(row + 1))
                    lines.RemoveAt(row + 1)
                    insertGroupOpen = False
                End If
            Case Else
                If String.IsNullOrEmpty(inputText) Then Return
                Dim start = 0
                For index = 0 To inputText.Length - 1
                    If Not Char.IsWhiteSpace(inputText(index)) Then Continue For
                    InsertText(inputText.Substring(start, index - start + 1))
                    insertGroupOpen = False
                    start = index + 1
                Next
                If start < inputText.Length Then InsertText(inputText.Substring(start))
        End Select
    End Sub

    Private Sub InsertText(text As String)
        Dim line = GetLine(row)
        BeginChange()
        lines(row) = bufferEncoding.GetBytes(line.Insert(column, text))
        column += text.Length
    End Sub

    Private Sub BeginChange()
        searchMatches = Nothing
        If mode = EditorMode.Insert AndAlso insertGroupOpen Then Return

        undoHistory.Push(New EditState(lines, row, column, revision))
        redoHistory.Clear()
        nextRevision += 1
        revision = nextRevision
        insertGroupOpen = mode = EditorMode.Insert
    End Sub

    Private Sub RestoreEdit(source As Stack(Of EditState), destination As Stack(Of EditState), emptyMessage As TextKey)
        If source.Count = 0 Then
            message = GetText(emptyMessage)
            Return
        End If

        destination.Push(New EditState(lines, row, column, revision))
        Dim state = source.Pop()
        lines = state.Lines
        row = state.Row
        column = state.Column
        revision = state.Revision
        searchMatches = Nothing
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
            Case "u"
                If parts.Length = 1 Then
                    mode = EditorMode.History
                Else
                    message = GetText(TextKey.UnexpectedArgument)
                End If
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
                ElseIf Dirty Then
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
                savedRevision = revision
                stopped = parts(0) = "wq"
                message = FormatText(TextKey.Saved, destination)
            Case "q", "q!"
                If parts.Length <> 1 Then
                    message = GetText(TextKey.UnexpectedArgument)
                ElseIf Dirty AndAlso parts(0) = "q" Then
                    message = GetText(TextKey.UnsavedChanges)
                Else
                    stopped = True
                End If
            Case Else
                message = FormatText(TextKey.UnknownCommand, command)
        End Select
    End Sub

    Private Sub OpenFile(arguments As String)
        If Dirty Then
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
            searchTerm = ""
            searchMatches = Nothing
            undoHistory.Clear()
            redoHistory.Clear()
            revision = 0
            savedRevision = 0
            nextRevision = 0
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                  TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            message = ex.Message
        End Try
    End Sub

    Private Sub SaveFile(destination As String)
        Dim content = String.Join(newline, lines.Select(Function(line) bufferEncoding.GetString(line)))
        Dim bytes = fileEncoding.GetBytes(content)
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
        Dim currentLine = GetLine(row)
        Dim matches = If(searchTerm.Length > 0, GetSearchMatches(), Nothing)
        Dim prompting = mode = EditorMode.Command OrElse mode = EditorMode.Search
        Dim selection = GetSelectionBounds()
        Dim cursor = DisplayWidth(currentLine.Substring(0, column))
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
                Dim line = If(lineIndex = row, currentLine, GetLine(lineIndex))
                Dim inSelectedRows = lineIndex >= selection.FirstRow AndAlso lineIndex <= selection.LastRow
                If mode = EditorMode.VisualLine AndAlso inSelectedRows Then
                    Dim selectedText = Clip(line, left, textWidth)
                    screen.Append(escape & "7m").Append(selectedText)
                    screen.Append(" "c, textWidth - DisplayWidth(selectedText))
                    screen.Append(escape & "27m")
                Else
                    Dim starts As List(Of Integer) = Nothing
                    If matches IsNot Nothing Then matches.TryGetValue(lineIndex, starts)
                    Dim cursorOffset = If(Not prompting AndAlso lineIndex = row, column, -1)
                    Dim charStart = 0
                    Dim charEnd = 0
                    If mode = EditorMode.VisualCharacter AndAlso inSelectedRows Then
                        charStart = If(lineIndex = selection.FirstRow, selection.FirstColumn, 0)
                        If lineIndex < selection.LastRow OrElse line.Length = 0 Then
                            line &= " "
                            charEnd = line.Length
                        Else
                            charEnd = NextColumn(line, selection.LastColumn)
                        End If
                    End If
                    screen.Append(Clip(line, left, textWidth, starts, searchTerm.Length, cursorOffset, charStart, charEnd))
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
                Case EditorMode.History
                    statusLabel = GetText(TextKey.HistoryMode)
                Case EditorMode.VisualLine
                    statusLabel = GetText(TextKey.VisualLineMode)
                Case EditorMode.VisualCharacter
                    statusLabel = GetText(TextKey.VisualCharacterMode)
                Case Else
                    statusLabel = FormatText(TextKey.CursorPosition, row + 1, lines.Count, cursor + 1)
            End Select
            Dim filename = If(filePath, GetText(TextKey.NoFilename))
            Dim marker = If(dirty, GetText(TextKey.ModifiedMarker), String.Empty)
            status = FormatText(TextKey.StatusLine, statusLabel, filename, marker)
        End If
        screen.Append(escape & height & ";1H" & Clip(status, statusStart, usableWidth) & escape & "K")
        screen.Append(escape & cursorRow & ";" & cursorColumn & "H" & escape & "?25h")
        Return screen.ToString()
    End Function

    Private Shared Function LineNumberText(number As Integer) As String
        Return number.ToString(Globalization.CultureInfo.InvariantCulture)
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

    Private Shared Function DisplayWidth(text As String) As Integer
        Dim width = 0
        Dim index = 0
        While index < text.Length
            Dim length = If(Char.IsSurrogatePair(text, index), 2, 1)
            width += CharacterWidth(text, index, length)
            index += length
        End While
        Return width
    End Function

    Private Shared Function CharacterWidth(text As String, index As Integer, length As Integer) As Integer
        Dim value = If(length = 2, Char.ConvertToUtf32(text, index), Convert.ToInt32(text(index)))
        If value = 9 Then Return 4
        If Globalization.CharUnicodeInfo.GetUnicodeCategory(text, index) = Globalization.UnicodeCategory.NonSpacingMark Then Return 0
        If (value >= &H2E80 AndAlso value <= &HA4CF) OrElse
            (value >= &HAC00 AndAlso value <= &HD7A3) OrElse
            (value >= &HFF01 AndAlso value <= &HFF60) OrElse
            (value >= &H1F300 AndAlso value <= &H1FAFF) OrElse
            (value >= &H20000 AndAlso value <= &H3FFFD) Then Return 2
        Return 1
    End Function

    Private Shared Function Clip(text As String, start As Integer, width As Integer,
                                 Optional matchStarts As List(Of Integer) = Nothing, Optional matchLength As Integer = 0,
                                 Optional cursorOffset As Integer = -1,
                                 Optional selectionStart As Integer = 0, Optional selectionEnd As Integer = 0) As String
        Const reverseStyle As String = "[7m"
        Dim result As New StringBuilder()
        Dim position = 0
        Dim index = 0
        Dim nextMatch = 0
        Dim matchEnd = 0
        Dim activeStyle As String = Nothing
        While index < text.Length
            Dim length = If(Char.IsSurrogatePair(text, index), 2, 1)
            Dim size = CharacterWidth(text, index, length)
            Dim ending = position + size
            If ending > start + width Then Exit While
            If matchStarts IsNot Nothing Then
                While nextMatch < matchStarts.Count AndAlso matchStarts(nextMatch) <= index
                    matchEnd = matchStarts(nextMatch) + matchLength
                    nextMatch += 1
                End While
            End If
            If (matchStarts IsNot Nothing OrElse selectionEnd > 0) AndAlso (position >= start OrElse ending > start) Then
                Dim nextStyle As String = Nothing
                If index >= selectionStart AndAlso index < selectionEnd Then
                    nextStyle = reverseStyle
                ElseIf index < matchEnd Then
                    nextStyle = If(index = cursorOffset, "[97;48;2;22;101;52m", "[30;48;2;216;247;220m")
                End If
                If activeStyle <> nextStyle Then
                    If activeStyle = reverseStyle Then
                        result.Append(ChrW(27) & "[27m")
                    ElseIf activeStyle IsNot Nothing AndAlso (nextStyle Is Nothing OrElse nextStyle = reverseStyle) Then
                        result.Append(ChrW(27) & "[39;49m")
                    End If
                    If nextStyle IsNot Nothing Then result.Append(ChrW(27)).Append(nextStyle)
                    activeStyle = nextStyle
                End If
            End If
            If position >= start Then
                If text(index) = ChrW(9) Then
                    result.Append(" "c, size)
                ElseIf Char.IsControl(text(index)) Then
                    result.Append("?"c)
                ElseIf length = 1 AndAlso Char.IsSurrogate(text(index)) Then
                    result.Append(ChrW(&HFFFD))
                Else
                    result.Append(text, index, length)
                End If
            ElseIf ending > start Then
                result.Append(" "c, ending - start)
            End If
            position = ending
            index += length
        End While
        If activeStyle IsNot Nothing Then
            result.Append(ChrW(27)).Append(If(activeStyle = reverseStyle, "[27m", "[39;49m"))
        End If
        Return result.ToString()
    End Function
End Class
