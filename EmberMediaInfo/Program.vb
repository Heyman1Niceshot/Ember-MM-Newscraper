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
Imports System.Runtime.InteropServices
Imports System.Text

''' <summary>
''' Reads the media information of one file with MediaInfo.dll and writes it to the standard output as JSON.
''' Ember runs this as its own process, so a damaged file that crashes or blocks MediaInfo.dll can't take Ember down.
''' </summary>
Module Program

    'exit codes, see also EmberAPI\clsAPIMediaInfoProcess.vb
    Private Const EXIT_OK As Integer = 0
    Private Const EXIT_USAGE As Integer = 2
    Private Const EXIT_NOTREADABLE As Integer = 3
    Private Const EXIT_ERROR As Integer = 4

    Private Const SEM_FAILCRITICALERRORS As UInteger = &H1UI
    Private Const SEM_NOGPFAULTERRORBOX As UInteger = &H2UI

    'every value that EmberAPI\clsAPIMediaInfo.vb asks for has to be listed here. The index is the MediaInfo stream kind
    Private ReadOnly StreamKinds As String() = {"General", "Visual", "Audio", "Text"}
    Private ReadOnly Parameters As String()() = {
        New String() {"Duration/String1", "FileSize"},
        New String() {"BitRate/String", "CodecID", "DisplayAspectRatio", "Duration/String1", "Format", "Format_Version", "Height",
                      "Language/String", "MultiView_Count", "MultiView_Layout", "ScanType", "Width"},
        New String() {"BitRate/String", "Channel(s)", "Channel(s)_Original", "CodecID", "CodecID/Hint", "Format", "Format_Profile", "Language/String"},
        New String() {"Forced/String", "Language/String"}
    }

    <DllImport("kernel32.dll")>
    Private Function SetErrorMode(ByVal uMode As UInteger) As UInteger
    End Function

    <DllImport("MediaInfo.dll")>
    Private Function MediaInfo_New() As IntPtr
    End Function

    <DllImport("MediaInfo.dll")>
    Private Sub MediaInfo_Delete(ByVal Handle As IntPtr)
    End Sub

    <DllImport("MediaInfo.dll")>
    Private Function MediaInfo_Open(ByVal Handle As IntPtr, <MarshalAs(UnmanagedType.LPWStr)> ByVal FileName As String) As UIntPtr
    End Function

    <DllImport("MediaInfo.dll")>
    Private Sub MediaInfo_Close(ByVal Handle As IntPtr)
    End Sub

    <DllImport("MediaInfo.dll")>
    Private Function MediaInfo_Count_Get(ByVal Handle As IntPtr, ByVal StreamKind As UIntPtr, ByVal StreamNumber As IntPtr) As UIntPtr
    End Function

    <DllImport("MediaInfo.dll")>
    Private Function MediaInfo_Get(ByVal Handle As IntPtr, ByVal StreamKind As UIntPtr, ByVal StreamNumber As UIntPtr, <MarshalAs(UnmanagedType.LPWStr)> ByVal Parameter As String, ByVal KindOfInfo As UIntPtr, ByVal KindOfSearch As UIntPtr) As IntPtr
    End Function

    Function Main(ByVal args As String()) As Integer
        If Not args.Length = 1 Then
            Console.Error.WriteLine("Usage: EmberMediaInfo.exe <file>")
            Return EXIT_USAGE
        End If

        'no message boxes, nobody could see or close them
        SetErrorMode(SEM_FAILCRITICALERRORS Or SEM_NOGPFAULTERRORBOX)

        Try
            Dim ptrHandle As IntPtr = MediaInfo_New()
            Try
                If MediaInfo_Open(ptrHandle, args(0)) = UIntPtr.Zero Then
                    Console.Error.WriteLine("The file can't be read")
                    Return EXIT_NOTREADABLE
                End If

                Dim bOutput As Byte() = New UTF8Encoding(False).GetBytes(CreateJSON(ptrHandle))
                Using stdOut As Stream = Console.OpenStandardOutput()
                    stdOut.Write(bOutput, 0, bOutput.Length)
                End Using
                Return EXIT_OK
            Finally
                MediaInfo_Close(ptrHandle)
                MediaInfo_Delete(ptrHandle)
            End Try
        Catch ex As Exception
            Console.Error.WriteLine(ex.Message)
            Return EXIT_ERROR
        End Try
    End Function

    Private Function CreateJSON(ByVal ptrHandle As IntPtr) As String
        Dim sbJSON As New StringBuilder("{")
        For iKind As Integer = 0 To StreamKinds.Length - 1
            If iKind > 0 Then sbJSON.Append(",")
            AppendString(sbJSON, StreamKinds(iKind))
            sbJSON.Append(":[")
            Dim iStreams As Integer = CInt(MediaInfo_Count_Get(ptrHandle, New UIntPtr(CUInt(iKind)), New IntPtr(-1)).ToUInt32)
            For iStream As Integer = 0 To iStreams - 1
                If iStream > 0 Then sbJSON.Append(",")
                sbJSON.Append("{")
                For iParameter As Integer = 0 To Parameters(iKind).Length - 1
                    If iParameter > 0 Then sbJSON.Append(",")
                    AppendString(sbJSON, Parameters(iKind)(iParameter))
                    sbJSON.Append(":")
                    'second last parameter: 1 = get the value, last parameter: 0 = search by name
                    AppendString(sbJSON, Marshal.PtrToStringUni(MediaInfo_Get(ptrHandle, New UIntPtr(CUInt(iKind)), New UIntPtr(CUInt(iStream)),
                                                                              Parameters(iKind)(iParameter), New UIntPtr(1UI), UIntPtr.Zero)))
                Next
                sbJSON.Append("}")
            Next
            sbJSON.Append("]")
        Next
        Return sbJSON.Append("}").ToString
    End Function

    Private Sub AppendString(ByVal sbJSON As StringBuilder, ByVal strValue As String)
        sbJSON.Append(""""c)
        If strValue IsNot Nothing Then
            For Each chrValue As Char In strValue
                Select Case chrValue
                    Case """"c, "\"c
                        sbJSON.Append("\"c).Append(chrValue)
                    Case Else
                        If Char.IsControl(chrValue) OrElse Char.IsSurrogate(chrValue) Then
                            sbJSON.Append("\u").Append(Convert.ToInt32(chrValue).ToString("x4"))
                        Else
                            sbJSON.Append(chrValue)
                        End If
                End Select
            Next
        End If
        sbJSON.Append(""""c)
    End Sub

End Module
