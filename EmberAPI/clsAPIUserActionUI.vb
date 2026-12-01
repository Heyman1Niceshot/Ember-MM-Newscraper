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

Imports System.Drawing
Imports System.Windows.Forms
Imports NLog

''' <summary>
''' Building blocks for every place where the user has to do something outside Ember (get an API key, sign in
''' with a code): links can be clicked AND copied, codes can be copied, keys can be pasted with one click.
''' </summary>
Public NotInheritable Class UserActionUI

#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

#End Region 'Fields

#Region "Constructors"

    Private Sub New()
    End Sub

#End Region 'Constructors

#Region "Methods"

    ''' <summary>
    ''' Opens a web page in the default browser
    ''' </summary>
    Public Shared Sub OpenUrl(ByVal strUrl As String)
        If String.IsNullOrEmpty(strUrl) Then Return
        Try
            Process.Start(New ProcessStartInfo(strUrl) With {.UseShellExecute = True})
        Catch ex As Exception
            logger.Error(ex, String.Format("[UserActionUI] [OpenUrl] {0}", strUrl))
            MessageBox.Show(String.Concat("Ember could not open your web browser. Please copy this address into your browser:", Environment.NewLine, Environment.NewLine, strUrl),
                            "Open web page", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub

    ''' <summary>
    ''' Copies text to the clipboard. The button (if any) shows "Copied!" for two seconds.
    ''' </summary>
    Public Shared Function CopyText(ByVal strText As String, Optional ByVal btnSource As Button = Nothing) As Boolean
        If String.IsNullOrEmpty(strText) Then Return False
        Try
            Clipboard.SetText(strText)
        Catch ex As Exception
            logger.Warn(ex, "[UserActionUI] [CopyText]")
            Return False
        End Try
        If btnSource IsNot Nothing AndAlso Not btnSource.IsDisposed Then
            Dim strOriginal As String = If(btnSource.Tag IsNot Nothing, btnSource.Tag.ToString, btnSource.Text)
            btnSource.Tag = strOriginal
            btnSource.Text = "Copied!"
            Dim tTimer As New Timer With {.Interval = 2000}
            AddHandler tTimer.Tick, Sub()
                                        tTimer.Stop()
                                        tTimer.Dispose()
                                        If Not btnSource.IsDisposed Then btnSource.Text = strOriginal
                                    End Sub
            tTimer.Start()
        End If
        Return True
    End Function

    ''' <summary>
    ''' A row with the web address in a read-only text box (it can be selected and copied), an "Open" button and a "Copy" button
    ''' </summary>
    Public Shared Function CreateLinkRow(ByVal strUrl As String, Optional ByVal iTextWidth As Integer = 300, Optional ByVal fntFont As Font = Nothing) As LinkRow
        Return New LinkRow(strUrl, iTextWidth, fntFont)
    End Function

    ''' <summary>
    ''' A row with text the user has to copy somewhere (a code, a name, a setting) in a read-only text box and a "Copy" button
    ''' </summary>
    Public Shared Function CreateCopyRow(ByVal strText As String, Optional ByVal iTextWidth As Integer = 300, Optional ByVal fntFont As Font = Nothing) As CopyRow
        Return New CopyRow(strText, iTextWidth, fntFont)
    End Function

    ''' <summary>
    ''' A "Paste" button that puts the clipboard text (without spaces and line breaks around it) into the text box
    ''' </summary>
    Public Shared Function CreatePasteButton(ByVal txtTarget As TextBox, Optional ByVal fntFont As Font = Nothing) As Button
        Dim btnPaste As New Button With {.Text = "Paste", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .UseVisualStyleBackColor = True, .Anchor = AnchorStyles.Left}
        If fntFont IsNot Nothing Then btnPaste.Font = fntFont
        AddHandler btnPaste.Click, Sub()
                                       Try
                                           If Clipboard.ContainsText Then
                                               txtTarget.Text = Clipboard.GetText.Trim
                                               txtTarget.Focus()
                                           End If
                                       Catch ex As Exception
                                           logger.Warn(ex, "[UserActionUI] [Paste]")
                                       End Try
                                   End Sub
        Return btnPaste
    End Function

    Friend Shared Function NewButton(ByVal strText As String, ByVal fntFont As Font) As Button
        Dim btnNew As New Button With {.Text = strText, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .UseVisualStyleBackColor = True, .Margin = New Padding(3, 0, 0, 0)}
        If fntFont IsNot Nothing Then btnNew.Font = fntFont
        Return btnNew
    End Function

    Friend Shared Function NewReadOnlyBox(ByVal strText As String, ByVal iTextWidth As Integer, ByVal fntFont As Font) As TextBox
        Dim txtNew As New TextBox With {.ReadOnly = True, .Text = strText, .Width = iTextWidth, .BackColor = SystemColors.Window, .Margin = New Padding(0, 1, 0, 0)}
        If fntFont IsNot Nothing Then txtNew.Font = fntFont
        'select everything on click, so the text can be copied with Ctrl+C right away
        AddHandler txtNew.Enter, Sub() txtNew.BeginInvoke(New MethodInvoker(Sub() txtNew.SelectAll()))
        AddHandler txtNew.MouseUp, Sub()
                                       If txtNew.SelectionLength = 0 Then txtNew.SelectAll()
                                   End Sub
        Return txtNew
    End Function

#End Region 'Methods

#Region "Nested Types"

    ''' <summary>
    ''' Web address that can be opened and copied
    ''' </summary>
    Public Class LinkRow
        Inherits FlowLayoutPanel

        Private ReadOnly txtUrl As TextBox
        Private ReadOnly btnOpen As Button
        Private ReadOnly btnCopy As Button

        Public Sub New(ByVal strUrl As String, ByVal iTextWidth As Integer, ByVal fntFont As Font)
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink
            WrapContents = False
            FlowDirection = FlowDirection.LeftToRight
            Margin = New Padding(3)
            txtUrl = NewReadOnlyBox(strUrl, iTextWidth, fntFont)
            btnOpen = NewButton("Open", fntFont)
            btnCopy = NewButton("Copy", fntFont)
            AddHandler btnOpen.Click, Sub() OpenUrl(Url)
            AddHandler btnCopy.Click, Sub() CopyText(Url, btnCopy)
            Controls.AddRange(New Control() {txtUrl, btnOpen, btnCopy})
        End Sub

        Public Property Url() As String
            Get
                Return txtUrl.Text
            End Get
            Set(value As String)
                txtUrl.Text = value
            End Set
        End Property

    End Class

    ''' <summary>
    ''' Text (code, name, setting) that can be copied
    ''' </summary>
    Public Class CopyRow
        Inherits FlowLayoutPanel

        Private ReadOnly txtValue As TextBox
        Private ReadOnly btnCopy As Button

        Public Sub New(ByVal strText As String, ByVal iTextWidth As Integer, ByVal fntFont As Font)
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink
            WrapContents = False
            FlowDirection = FlowDirection.LeftToRight
            Margin = New Padding(3)
            txtValue = NewReadOnlyBox(strText, iTextWidth, fntFont)
            btnCopy = NewButton("Copy", Nothing)
            AddHandler btnCopy.Click, Sub() CopyText(Value, btnCopy)
            Controls.AddRange(New Control() {txtValue, btnCopy})
        End Sub

        Public Property Value() As String
            Get
                Return txtValue.Text
            End Get
            Set(value As String)
                txtValue.Text = value
            End Set
        End Property

    End Class

#End Region 'Nested Types

End Class
