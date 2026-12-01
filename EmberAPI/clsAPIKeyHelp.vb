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
Imports System.Threading
Imports System.Windows.Forms

''' <summary>
''' Step-by-step help for getting an API key, shown when the user clicks the (i) icon next to a key field
''' or when a scraper needs a key that is missing. The web page can be opened AND copied, and the key can be
''' pasted with one click and put into the settings with "Use this key".
''' </summary>
Public NotInheritable Class KeyHelp

#Region "Key help texts"

    Public Const TMDBKeyUrl As String = "https://www.themoviedb.org/settings/api"
    Public Const TMDBKeySteps As String =
        "Ember already has a built-in TMDB key, so your own key is optional." & vbCrLf &
        "1. Create a free account at themoviedb.org (or log in)." & vbCrLf &
        "2. Open the page below (click Open, or click Copy and paste it into your browser)." & vbCrLf &
        "3. Click ""Create"" (or ""Request an API key""), choose ""Developer"" and accept the terms." & vbCrLf &
        "4. Fill in the form. Application name: Ember Media Manager. Use: personal." & vbCrLf &
        "5. Copy the ""API Key"" (the short one, NOT the long ""API Read Access Token"")." & vbCrLf &
        "6. Click Paste below, then ""Use this key"", then OK/Apply in the settings window."

    Public Const FanartTVKeyUrl As String = "https://fanart.tv/get-an-api-key/"
    Public Const FanartTVKeySteps As String =
        "Ember already has a built-in fanart.tv key, so your own key is optional." & vbCrLf &
        "With your own key new images show up after 48 hours instead of 7 days." & vbCrLf &
        "1. Create a free account at fanart.tv (or log in)." & vbCrLf &
        "2. Open the page below (click Open, or click Copy and paste it into your browser). Your personal API key is shown there." & vbCrLf &
        "3. Copy the key." & vbCrLf &
        "4. Click Paste below, then ""Use this key"", then OK/Apply in the settings window."

#End Region 'Key help texts

#Region "Constructors"

    Private Sub New()
    End Sub

#End Region 'Constructors

#Region "Methods"

    ''' <summary>
    ''' Shows the steps, the web page (Open + Copy) and, if txtTarget is given, a key box with a Paste button.
    ''' "Use this key" calls unlock first when txtTarget is disabled (e.g. clicks "Use my own API key"), then fills txtTarget.
    ''' Can be called from any thread when txtTarget is Nothing.
    ''' </summary>
    Public Shared Sub Show(ByVal strTitle As String, ByVal strSteps As String, ByVal strUrl As String,
                           Optional ByVal txtTarget As TextBox = Nothing,
                           Optional ByVal unlock As Action = Nothing,
                           Optional ByVal strReason As String = "")
        If txtTarget Is Nothing AndAlso Thread.CurrentThread.GetApartmentState <> ApartmentState.STA Then
            'clipboard and dialogs need an STA thread (scrapers run on background threads)
            Dim tThread As New Thread(Sub() Show(strTitle, strSteps, strUrl, Nothing, Nothing, strReason))
            tThread.SetApartmentState(ApartmentState.STA)
            tThread.Start()
            tThread.Join()
            Return
        End If
        Using dlg As New dlgKeyHelp(strTitle, strSteps, strUrl, txtTarget, unlock, strReason)
            Dim cOwner As Control = If(txtTarget IsNot Nothing, txtTarget.TopLevelControl, Nothing)
            If cOwner IsNot Nothing Then
                dlg.StartPosition = FormStartPosition.CenterParent
                dlg.ShowDialog(cOwner)
            Else
                dlg.TopMost = True
                dlg.ShowDialog()
            End If
        End Using
    End Sub

#End Region 'Methods

#Region "Nested Types"

    Private Class dlgKeyHelp
        Inherits Form

        Private ReadOnly _txtTarget As TextBox
        Private ReadOnly _unlock As Action
        Private ReadOnly txtKey As New TextBox

        Public Sub New(ByVal strTitle As String, ByVal strSteps As String, ByVal strUrl As String,
                       ByVal txtTarget As TextBox, ByVal unlock As Action, ByVal strReason As String)
            _txtTarget = txtTarget
            _unlock = unlock

            Text = strTitle
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterScreen
            Font = New Font("Segoe UI", 9.0!)
            AutoScaleMode = AutoScaleMode.Dpi
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink

            Dim pnl As New TableLayoutPanel With {
                .AutoSize = True,
                .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                .ColumnCount = 1,
                .Padding = New Padding(12),
                .Dock = DockStyle.Fill
            }

            If Not String.IsNullOrEmpty(strReason) Then
                pnl.Controls.Add(New Label With {.AutoSize = True, .MaximumSize = New Size(540, 0), .Font = New Font("Segoe UI", 9.0!, FontStyle.Bold),
                                                 .Text = strReason, .Margin = New Padding(3, 3, 3, 9)})
            End If
            pnl.Controls.Add(New Label With {.AutoSize = True, .MaximumSize = New Size(540, 0), .Text = strSteps})
            pnl.Controls.Add(UserActionUI.CreateLinkRow(strUrl, 360))

            Dim pnlButtons As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.LeftToRight,
                                                       .WrapContents = False, .Margin = New Padding(0, 9, 0, 0)}
            Dim btnClose As New Button With {.Text = "Close", .AutoSize = True, .DialogResult = DialogResult.Cancel, .UseVisualStyleBackColor = True}

            If _txtTarget IsNot Nothing Then
                pnl.Controls.Add(New Label With {.AutoSize = True, .Text = "Your key:", .Margin = New Padding(3, 9, 3, 0)})
                Dim pnlKey As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.LeftToRight,
                                                       .WrapContents = False, .Margin = New Padding(3)}
                txtKey.Width = 360
                txtKey.Margin = New Padding(0, 1, 0, 0)
                txtKey.Text = _txtTarget.Text
                pnlKey.Controls.Add(txtKey)
                Dim btnPaste As Button = UserActionUI.CreatePasteButton(txtKey)
                btnPaste.Margin = New Padding(3, 0, 0, 0)
                pnlKey.Controls.Add(btnPaste)
                pnl.Controls.Add(pnlKey)

                Dim btnUse As New Button With {.Text = "Use this key", .AutoSize = True, .UseVisualStyleBackColor = True}
                AddHandler btnUse.Click, AddressOf btnUse_Click
                pnlButtons.Controls.Add(btnUse)
                AcceptButton = btnUse
            End If
            pnlButtons.Controls.Add(btnClose)
            pnl.Controls.Add(pnlButtons)

            Controls.Add(pnl)
            CancelButton = btnClose
        End Sub

        Private Sub btnUse_Click(sender As Object, e As EventArgs)
            'keys never contain spaces or line breaks: remove any that came along with the copy
            Dim strKey As String = String.Concat(txtKey.Text.Where(Function(c) Not Char.IsWhiteSpace(c)))
            If String.IsNullOrEmpty(strKey) Then
                MessageBox.Show("Please paste your key first (copy it on the web page, then click Paste).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
                txtKey.Focus()
                Return
            End If
            If Not _txtTarget.Enabled AndAlso _unlock IsNot Nothing Then _unlock()
            _txtTarget.Text = strKey
            DialogResult = DialogResult.OK
        End Sub
    End Class

#End Region 'Nested Types

End Class
