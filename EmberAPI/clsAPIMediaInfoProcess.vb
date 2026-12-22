' ################################################################################
' #                             EMBER MEDIA MANAGER                              #
' ################################################################################
' ################################################################################
' # This file is part of Ember Media Manager.                                    #
' #                                                                              #
' # Ember Media Manager is free software: you can redistribute it and/or modify  #
' # it under the terms of the GNU General Public License as published by         #
' # the Free Software Foundation, either version 3 of the License, or            #
' # (at your option) any later version.                                          #
' #                                                                              #
' # Ember Media Manager is distributed in the hope that it will be useful,       #
' # but WITHOUT ANY WARRANTY; without even the implied warranty of               #
' # MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the                #
' # GNU General Public License for more details.                                 #
' #                                                                              #
' # You should have received a copy of the GNU General Public License            #
' # along with Ember Media Manager.  If not, see <http://www.gnu.org/licenses/>. #
' ################################################################################

Imports System.IO
Imports System.Text
Imports System.Threading.Tasks
Imports Newtonsoft.Json
Imports NLog

''' <summary>
''' The values that MediaInfo has found in one file
''' </summary>
Friend Class MediaInfoResult

    'stream kind -> streams -> parameter name -> value
    Private ReadOnly _streams As Dictionary(Of String, List(Of Dictionary(Of String, String)))

    Friend Sub New()
        _streams = New Dictionary(Of String, List(Of Dictionary(Of String, String)))
    End Sub

    Private Sub New(ByVal streams As Dictionary(Of String, List(Of Dictionary(Of String, String))))
        _streams = streams
    End Sub

    ''' <returns><c>Nothing</c> if the text isn't a valid result</returns>
    Friend Shared Function FromJSON(ByVal strJSON As String) As MediaInfoResult
        Try
            Dim streams = JsonConvert.DeserializeObject(Of Dictionary(Of String, List(Of Dictionary(Of String, String))))(strJSON)
            If streams Is Nothing OrElse Not streams.ContainsKey("General") Then Return Nothing
            Return New MediaInfoResult(streams)
        Catch ex As JsonException
            Return Nothing
        End Try
    End Function

    Friend ReadOnly Property HasStreams() As Boolean
        Get
            Return Count(MediaInfo.StreamKind.Visual) > 0 OrElse Count(MediaInfo.StreamKind.Audio) > 0 OrElse Count(MediaInfo.StreamKind.Text) > 0
        End Get
    End Property

    Friend Function Count(ByVal kind As MediaInfo.StreamKind) As Integer
        Dim lstStreams As List(Of Dictionary(Of String, String)) = Nothing
        Return If(_streams.TryGetValue(kind.ToString, lstStreams), lstStreams.Count, 0)
    End Function

    Friend Function GetValue(ByVal kind As MediaInfo.StreamKind, ByVal number As Integer, ByVal parameter As String) As String
        Dim strValue As String = Nothing
        If number < Count(kind) AndAlso _streams(kind.ToString)(number).TryGetValue(parameter, strValue) Then Return If(strValue, String.Empty)
        Return String.Empty
    End Function

End Class

''' <summary>
''' Runs MediaInfo in its own process (Bin\EmberMediaInfo.exe), so a damaged file can't crash or block Ember.
''' The idea is from SirRedwind's fork.
''' </summary>
Friend Class MediaInfoProcess

    Private Const TimeoutInSeconds As Integer = 120

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Friend Shared ReadOnly Property ExecutablePath() As String
        Get
            Return Path.Combine(Functions.AppPath, "Bin", "EmberMediaInfo.exe")
        End Get
    End Property

    Friend Shared ReadOnly Property LibraryPath() As String
        Get
            Return Path.Combine(Functions.AppPath, "Bin", "MediaInfo.dll")
        End Get
    End Property

    ''' <summary>
    ''' Get the media information of a file
    ''' </summary>
    ''' <param name="useCache">Use a saved result if the file hasn't changed since then, and save new results</param>
    ''' <param name="forceScan">Scan the file even if there is a saved result</param>
    ''' <param name="isCancelled">Optional. The scan is stopped as soon as this returns True</param>
    ''' <returns>An empty result if the file can't be scanned, so existing information is kept</returns>
    Friend Shared Function Scan(ByVal strPath As String, ByVal useCache As Boolean, ByVal forceScan As Boolean, ByVal isCancelled As Func(Of Boolean)) As MediaInfoResult
        Dim strStamp As String = If(useCache, MediaInfoCache.ReadStamp(strPath), Nothing)

        If strStamp IsNot Nothing AndAlso Not forceScan Then
            Dim strSaved As String = MediaInfoCache.Load(strPath, strStamp)
            If strSaved IsNot Nothing Then
                Dim savedResult As MediaInfoResult = MediaInfoResult.FromJSON(strSaved)
                If savedResult IsNot Nothing Then
                    logger.Trace(String.Format("[MediaInfo] Saved result used for ""{0}""", strPath))
                    Return savedResult
                End If
            End If
        End If

        Dim strOutput As String = Run(strPath, isCancelled)
        If strOutput Is Nothing Then Return New MediaInfoResult

        Dim result As MediaInfoResult = MediaInfoResult.FromJSON(strOutput)
        If result Is Nothing Then
            logger.Warn(String.Format("[MediaInfo] The result for ""{0}"" can't be read, existing information is kept", strPath))
            Return New MediaInfoResult
        End If

        'don't save the result of a file that was still being copied while it was scanned
        If strStamp IsNot Nothing AndAlso result.HasStreams AndAlso strStamp = MediaInfoCache.ReadStamp(strPath) Then
            MediaInfoCache.Save(strPath, strStamp, strOutput)
        End If
        Return result
    End Function

    ''' <returns>The output of the process, or <c>Nothing</c> if it has failed</returns>
    Private Shared Function Run(ByVal strPath As String, ByVal isCancelled As Func(Of Boolean)) As String
        If isCancelled IsNot Nothing AndAlso isCancelled() Then Return Nothing

        Dim swDuration As Stopwatch = Stopwatch.StartNew
        Try
            Using mProcess As New Process
                mProcess.StartInfo = New ProcessStartInfo With {
                    .Arguments = String.Concat("""", strPath, """"),
                    .CreateNoWindow = True,
                    .FileName = ExecutablePath,
                    .RedirectStandardError = True,
                    .RedirectStandardOutput = True,
                    .StandardOutputEncoding = Encoding.UTF8,
                    .UseShellExecute = False
                }
                mProcess.Start()

                Dim tOutput As Task(Of String) = mProcess.StandardOutput.ReadToEndAsync
                Dim tError As Task(Of String) = mProcess.StandardError.ReadToEndAsync

                While Not mProcess.WaitForExit(100)
                    Dim bCancelled As Boolean = isCancelled IsNot Nothing AndAlso isCancelled()
                    If bCancelled OrElse swDuration.Elapsed.TotalSeconds > TimeoutInSeconds Then
                        Try
                            mProcess.Kill()
                        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception
                            'it has just finished or is already closing
                        End Try
                        If Not bCancelled Then logger.Warn(String.Format("[MediaInfo] ""{0}"" was skipped after {1} seconds, existing information is kept", strPath, TimeoutInSeconds))
                        Return Nothing
                    End If
                End While

                If Not Task.WaitAll(New Task() {tOutput, tError}, 5000) OrElse Not mProcess.ExitCode = 0 Then
                    logger.Warn(String.Format("[MediaInfo] ""{0}"" can't be scanned (exit code 0x{1:X}), existing information is kept. {2}",
                                              strPath, mProcess.ExitCode, If(tError.IsCompleted, tError.Result.Trim, String.Empty)))
                    Return Nothing
                End If

                logger.Trace(String.Format("[MediaInfo] ""{0}"" scanned in {1} ms", strPath, swDuration.ElapsedMilliseconds))
                Return tOutput.Result
            End Using
        Catch ex As Exception
            logger.Error(ex, String.Format("[MediaInfo] ""{0}"" can't be scanned", strPath))
            Return Nothing
        End Try
    End Function

End Class
