Option Strict On
Option Explicit On

Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Runtime.InteropServices.WindowsRuntime
Imports System.Text
Imports System.Threading
Imports System.Windows.Forms

Partial Public Class Editor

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
            owner.visualSelection.CopyLinesOrText(
                Sub()
                    CopyLines(bounds.FirstRow, bounds.LastRow)
                End Sub,
                Sub()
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
            )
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
            owner._mode = owner.normalState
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

            owner.editing.BeginChange()
            owner.lines(owner.row) = encoded(0)
            owner.lines.InsertRange(owner.row + 1, encoded.Skip(1))
            owner.row += last
            owner.column = PreviousColumn(encoded(last), pastedEnd)
        End Sub
    End Class

    Private Shared ReadOnly bufferEncoding As New UTF8Encoding(False, True)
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
    Private ReadOnly helpScreen As HelpViewStatus
    Private showLineNumbers As Boolean
    Private pendingOperator As Char
    Private ReadOnly clipboardHandler As ClipboardOperations
    Private ReadOnly visualSelection As VisualSelectionStatus
    Private ReadOnly normalState As EditorNormalStatus
    Private _mode As IEditorStatus
    Private ReadOnly Property mode As EditorMode
        Get
            Return _mode.Mode
        End Get
    End Property

    Private ReadOnly commandInput As EditorCommandStatus
    Private ReadOnly search As EditorSearchStatus
    Private message As String = ""
    'Private ReadOnly history As EditHistory
    Private ReadOnly editing As EditOperationsStatus
    Private stopped As Boolean

    Public Sub New(path As String, Optional encodingName As String = Nothing)
        Me.New(path, encodingName, Nothing)
    End Sub

    Friend Sub New(path As String, encodingName As String, writeClipboard As Action(Of String),
                   Optional readClipboard As Func(Of String) = Nothing)
        clipboardHandler = New ClipboardOperations(Me, writeClipboard, readClipboard)
        visualSelection = New VisualSelectionStatus(Me)
        ' history = New EditHistory(Me)
        helpScreen = New HelpViewStatus(Me)
        editing = New EditOperationsStatus(Me)
        search = New EditorSearchStatus(Me)
        commandInput = New EditorCommandStatus(Me)
        normalState = New EditorNormalStatus(Me)
        Me._mode = normalState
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

    ''' <summary>
    ''' 入力キーを現在のモードに応じて処理します。
    ''' </summary>
    ''' <param name="key">処理対象のキー入力情報。</param>
    ''' <param name="inputText">IME経由などで入力された文字列。</param>
    Public Sub HandleKey(key As ConsoleKeyInfo, Optional inputText As String = Nothing)
        message = ""
        Dim previousOperator = pendingOperator
        pendingOperator = ChrW(0)
        Select Case True
            Case mode = EditorMode.Search
                search.HandleKey(key.Key, inputText)

            Case mode = EditorMode.Command
                commandInput.HandleKey(key.Key, inputText)

            Case mode = EditorMode.Help
                helpScreen.HandleKey(key.Key)

            Case mode = EditorMode.Normal AndAlso key.Key = ConsoleKey.R AndAlso
                 key.Modifiers = ConsoleModifiers.Control
                editing.Redo()

            Case key.Key >= ConsoleKey.LeftArrow AndAlso key.Key <= ConsoleKey.DownArrow
                MoveCursor(key.Key)

            Case _mode.IsSelectionActive
                visualSelection.HandleKey(key.Key, key.KeyChar)

            Case mode = EditorMode.Insert
                editing.HandleKey(key.Key, inputText)

            Case Else
                If key.Key = ConsoleKey.Escape Then
                    ' 選択を解除してノーマルモードへ戻す
                    _mode = normalState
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
                        Case "i"c, "a"c, "I"c, "o"c
                            editing.StartInsert(key.KeyChar)
                        Case "u"c
                            editing.Undo()
                        Case "V"c, "v"c
                            visualSelection.Start(linewise:=key.KeyChar = "V"c)
                        Case "x"c
                            editing.DeleteCharacter()
                        Case "d"c, "y"c, "c"c
                            If previousOperator = key.KeyChar Then
                                If key.KeyChar = "d"c Then
                                    editing.DeleteCurrentLine()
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
                            commandInput.StartInput()
                        Case "/"c
                            search.StartInput()
                    End Select
                End If
        End Select

        ' ノーマルモードと選択中は行末を超えないようにカーソル位置を補正
        If _mode.IsEndOfLine Then
            Dim line = GetLine(row)
            column = Math.Min(column, PreviousColumn(line, line.Length))
        End If
    End Sub

    Private Shared Function IsValidPromptInput(text As String) As Boolean
        If String.IsNullOrEmpty(text) Then Return False

        Try
            Return bufferEncoding.GetByteCount(text) > 0
        Catch ex As EncoderFallbackException
            Return False
        End Try
    End Function

    Private Function RemoveLastInputCharacter(text As String) As String
        Dim bytes = bufferEncoding.GetBytes(text)
        Dim previous = PreviousColumn(bytes, bytes.Length)
        Return text.Substring(0, bufferEncoding.GetCharCount(bytes, 0, previous))
    End Function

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
        Return _mode.Render(width, height)
    End Function

    Private Function EditorRender(width As Integer, height As Integer) As String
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
                    Dim cursorOffset = If(Not Me._mode.IsPrompting AndAlso lineIndex = row, currentOffset, -1)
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
        If Me._mode.IsPrompting Then
            status = _mode.Prompt
            Dim length = DisplayWidth(status)
            statusStart = Math.Max(0, length - usableWidth + 1)
            cursorRow = height
            cursorColumn = length - statusStart + 1
        ElseIf status.Length = 0 Then
            Dim statusLabel = _mode.GetStatusLabel(row, lines.Count, cursor)

            Dim filename = If(filePath, GetText(TextKey.NoFilename))
            Dim marker = If(editing.IsDirty, GetText(TextKey.ModifiedMarker), String.Empty)
            status = FormatText(TextKey.StatusLine, statusLabel, filename, marker)
        End If
        screen.Append(escape & height & ";1H" & Clip(status, statusStart, usableWidth) & escape & "K")
        screen.Append(escape & cursorRow & ";" & cursorColumn & "H" & escape & "?25h")
        Return screen.ToString()
    End Function

End Class
