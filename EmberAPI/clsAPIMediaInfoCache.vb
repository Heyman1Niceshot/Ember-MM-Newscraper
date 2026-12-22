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

Imports System.Data.SQLite
Imports System.IO
Imports System.Runtime.InteropServices
Imports Microsoft.Win32.SafeHandles
Imports NLog

''' <summary>
''' Keeps MediaInfo results in the profile folder, so an unchanged file doesn't have to be scanned again.
''' Based on the cache in SirRedwind's fork.
''' </summary>
Friend Class MediaInfoCache

    Private Const FileName As String = "MediaInfoCache.db"
    Private Const MaxDays As Integer = 90
    Private Const MaxEntries As Integer = 20000

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly objLock As New Object
    Private Shared bIsUnavailable As Boolean = False

    <StructLayout(LayoutKind.Sequential)>
    Private Structure HandleInformation
        Public Attributes As UInteger
        Public CreationTime As ComTypes.FILETIME
        Public LastAccessTime As ComTypes.FILETIME
        Public LastWriteTime As ComTypes.FILETIME
        Public Volume As UInteger
        Public SizeHigh As UInteger
        Public SizeLow As UInteger
        Public LinkCount As UInteger
        Public IndexHigh As UInteger
        Public IndexLow As UInteger
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure BasicInformation
        Public CreationTime As Long
        Public LastAccessTime As Long
        Public LastWriteTime As Long
        Public ChangeTime As Long
        Public Attributes As UInteger
    End Structure

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, ExactSpelling:=True)>
    Private Shared Function CreateFileW(ByVal path As String, ByVal access As UInteger, ByVal share As FileShare, ByVal security As IntPtr,
                                        ByVal disposition As FileMode, ByVal flags As UInteger, ByVal template As IntPtr) As SafeFileHandle
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function GetFileInformationByHandle(ByVal handle As SafeFileHandle, ByRef info As HandleInformation) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function GetFileInformationByHandleEx(ByVal handle As SafeFileHandle, ByVal infoClass As Integer,
                                                         ByRef info As BasicInformation, ByVal size As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function

    ''' <summary>
    ''' Get a text that changes whenever the file is changed or replaced
    ''' </summary>
    ''' <returns><c>Nothing</c> if the drive doesn't provide what is needed for that</returns>
    Friend Shared Function ReadStamp(ByVal strPath As String) As String
        Const FILE_READ_ATTRIBUTES As UInteger = &H80UI
        Const FileBasicInfo As Integer = 0

        Using hFile As SafeFileHandle = CreateFileW(strPath, FILE_READ_ATTRIBUTES, FileShare.ReadWrite Or FileShare.Delete, IntPtr.Zero, FileMode.Open, 0UI, IntPtr.Zero)
            If hFile.IsInvalid Then Return Nothing

            Dim hInfo As HandleInformation
            Dim bInfo As BasicInformation
            If Not GetFileInformationByHandle(hFile, hInfo) OrElse (hInfo.IndexHigh = 0 AndAlso hInfo.IndexLow = 0) Then Return Nothing
            If Not GetFileInformationByHandleEx(hFile, FileBasicInfo, bInfo, CUInt(Marshal.SizeOf(bInfo))) OrElse bInfo.LastWriteTime <= 0 Then Return Nothing

            Return String.Format("{0:X8}:{1:X8}{2:X8}:{3:X8}{4:X8}:{5:X16}:{6:X16}:{7:X16}", hInfo.Volume, hInfo.IndexHigh, hInfo.IndexLow,
                                 hInfo.SizeHigh, hInfo.SizeLow, bInfo.CreationTime, bInfo.LastWriteTime, bInfo.ChangeTime)
        End Using
    End Function

    ''' <summary>
    ''' Results of another MediaInfo version aren't used
    ''' </summary>
    Private Shared Function GetScannerStamp() As String
        Return String.Concat(ReadStamp(MediaInfoProcess.ExecutablePath), "|", ReadStamp(MediaInfoProcess.LibraryPath))
    End Function

    ''' <returns><c>Nothing</c> if there is no saved result for the file as it is now</returns>
    Friend Shared Function Load(ByVal strPath As String, ByVal strStamp As String) As String
        Dim strResult As String = Nothing
        Run(Sub(connection)
                Using command As SQLiteCommand = connection.CreateCommand
                    command.CommandText = "SELECT result FROM results WHERE path = @path AND stamp = @stamp AND scanner = @scanner;"
                    command.Parameters.AddWithValue("@path", strPath)
                    command.Parameters.AddWithValue("@stamp", strStamp)
                    command.Parameters.AddWithValue("@scanner", GetScannerStamp)
                    strResult = TryCast(command.ExecuteScalar, String)
                End Using
            End Sub)
        Return strResult
    End Function

    Friend Shared Sub Save(ByVal strPath As String, ByVal strStamp As String, ByVal strResult As String)
        Run(Sub(connection)
                Using transaction As SQLiteTransaction = connection.BeginTransaction
                    Using command As SQLiteCommand = connection.CreateCommand
                        command.CommandText = String.Concat("INSERT OR REPLACE INTO results (path, stamp, scanner, saved, result) VALUES (@path, @stamp, @scanner, @now, @result); ",
                                                            "DELETE FROM results WHERE saved < @oldest; ",
                                                            "DELETE FROM results WHERE path IN (SELECT path FROM results ORDER BY saved DESC LIMIT -1 OFFSET @max);")
                        command.Parameters.AddWithValue("@path", strPath)
                        command.Parameters.AddWithValue("@stamp", strStamp)
                        command.Parameters.AddWithValue("@scanner", GetScannerStamp)
                        command.Parameters.AddWithValue("@now", Date.UtcNow.Ticks)
                        command.Parameters.AddWithValue("@result", strResult)
                        command.Parameters.AddWithValue("@oldest", Date.UtcNow.AddDays(-MaxDays).Ticks)
                        command.Parameters.AddWithValue("@max", MaxEntries)
                        command.ExecuteNonQuery()
                    End Using
                    transaction.Commit()
                End Using
            End Sub)
    End Sub

    Private Shared Sub Run(ByVal action As Action(Of SQLiteConnection))
        SyncLock objLock
            If bIsUnavailable Then Return
            Dim strCacheFile As String = Path.Combine(Master.SettingsPath, FileName)
            Try
                Dim connectionString As New SQLiteConnectionStringBuilder With {.DataSource = strCacheFile, .DefaultTimeout = 2, .Pooling = False}
                Using connection As New SQLiteConnection(connectionString.ConnectionString)
                    connection.Open()
                    Using command As SQLiteCommand = connection.CreateCommand
                        command.CommandText = String.Concat("CREATE TABLE IF NOT EXISTS results (path TEXT PRIMARY KEY, stamp TEXT NOT NULL, scanner TEXT NOT NULL, saved INTEGER NOT NULL, result TEXT NOT NULL); ",
                                                            "CREATE INDEX IF NOT EXISTS ix_results_saved ON results(saved);")
                        command.ExecuteNonQuery()
                    End Using
                    action(connection)
                End Using
            Catch ex As Exception
                'everything still works without saved results, the files are just scanned again
                bIsUnavailable = True
                logger.Warn(ex, String.Format("[MediaInfo] ""{0}"" can't be used, results are not saved until Ember is started again", strCacheFile))
                Dim sqlError As SQLiteException = TryCast(ex, SQLiteException)
                If sqlError IsNot Nothing AndAlso (sqlError.ResultCode = SQLiteErrorCode.Corrupt OrElse sqlError.ResultCode = SQLiteErrorCode.NotADb) Then
                    Try
                        'it only holds results that can be read again, so start with a new file next time
                        File.Delete(strCacheFile)
                    Catch exDelete As Exception When TypeOf exDelete Is IOException OrElse TypeOf exDelete Is UnauthorizedAccessException
                    End Try
                End If
            End Try
        End SyncLock
    End Sub

End Class
