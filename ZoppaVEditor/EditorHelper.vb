Option Strict On
Option Explicit On

Imports System.ComponentModel
Imports System.IO
Imports System.Security.Principal

''' <summary>
''' ヘルパーモジュールです。
''' </summary>
Module EditorHelper

    ''' <summary>
    ''' デコードできない文字を置換するための文字列です。
    ''' </summary>
    Public Const DecodeReplacement As String = "�"

    ''' <summary>
    ''' 現在のプロセスを管理者権限で再起動します。
    ''' </summary>
    ''' <param name="filePath">再起動後に開く対象ファイルパス。</param>
    ''' <returns>成功時はNothing、失敗時は表示用メッセージ。</returns>
    Friend Function RestartAsAdministrator(filePath As String, codePage As Integer) As String
        Const errorCancelled As Integer = 1223

        Try
            ' 管理者権限で実行中かどうかを確認、実行中であれば再起動不要
            Using identity = WindowsIdentity.GetCurrent()
                Dim principal As New WindowsPrincipal(identity)
                If principal.IsInRole(WindowsBuiltInRole.Administrator) Then
                    Return GetText(TextKey.AdminAlreadyElevated)
                End If
            End Using

            ' 管理者権限で再起動するためのプロセスを開始
            Dim startInfo As New ProcessStartInfo With {
                .FileName = GetType(Program).Assembly.Location,
                .WorkingDirectory = Environment.CurrentDirectory,
                .UseShellExecute = True,
                .Verb = "runas",
                .Arguments = "--encoding " & codePage.ToString(Globalization.CultureInfo.InvariantCulture)
            }

            ' 引数が指定されている場合は、再起動後に開く対象ファイルパスを引数として渡す
            If filePath IsNot Nothing Then
                Dim fullPath = Path.GetFullPath(filePath)
                Dim trailingSlashes = fullPath.Length - fullPath.TrimEnd("\"c).Length
                startInfo.Arguments &= " """ & fullPath & New String("\"c, trailingSlashes) & """"
            End If
            Using elevated = Process.Start(startInfo)
                If elevated Is Nothing Then Return GetText(TextKey.AdminRestartFailed)
            End Using
            Return Nothing

        Catch ex As Win32Exception When ex.NativeErrorCode = errorCancelled
            Return GetText(TextKey.AdminRestartCancelled)

        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse
                                   TypeOf ex Is IOException OrElse
                                   TypeOf ex Is ArgumentException OrElse
                                   TypeOf ex Is InvalidOperationException OrElse
                                   TypeOf ex Is UnauthorizedAccessException OrElse
                                   TypeOf ex Is System.Security.SecurityException
            Return GetText(TextKey.AdminRestartFailed) & " " & ex.Message
        End Try
    End Function

End Module
