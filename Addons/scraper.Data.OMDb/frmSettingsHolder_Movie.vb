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

Imports EmberAPI

Public Class frmSettingsHolder_Movie

#Region "Events"

    Public Event ModuleSettingsChanged()
    Public Event SetupScraperChanged(ByVal state As Boolean, ByVal difforder As Integer)
    Public Event SetupNeedsRestart()

#End Region 'Events

#Region "Methods"

    Public Sub New()
        InitializeComponent()
        Setup()
    End Sub

    Private Sub pbTMDBApiKeyInfo_Click(sender As Object, e As EventArgs) Handles pbApiKeyInfo.Click
        Functions.Launch(My.Resources.urlApiKey)
    End Sub

    Private Sub btnDown_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnDown.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.AssemblyName = OMDb_Data._AssemblyName).ModuleOrder
        If order < ModulesManager.Instance.externalScrapersModules_Data_Movie.Count - 1 Then
            ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.ModuleOrder = order + 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.AssemblyName = OMDb_Data._AssemblyName).ModuleOrder = order + 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, 1)
            OrderChanged()
        End If
    End Sub

    Private Sub btnUp_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnUp.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.AssemblyName = OMDb_Data._AssemblyName).ModuleOrder
        If order > 0 Then
            ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.ModuleOrder = order - 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.AssemblyName = OMDb_Data._AssemblyName).ModuleOrder = order - 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, -1)
            OrderChanged()
        End If
    End Sub

    Private Sub cbEnabled_CheckedChanged(ByVal sender As Object, ByVal e As EventArgs) Handles chkEnabled.CheckedChanged
        RaiseEvent SetupScraperChanged(chkEnabled.Checked, 0)
    End Sub

    Private Sub CheckBox_CheckedChanged(ByVal sender As Object, ByVal e As EventArgs) Handles chkIMDb.CheckedChanged, chkMetascore.CheckedChanged, chkTomatometer.CheckedChanged, txtApiKey.TextChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Sub OrderChanged()
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_Movie.FirstOrDefault(Function(p) p.AssemblyName = OMDb_Data._AssemblyName).ModuleOrder
        If ModulesManager.Instance.externalScrapersModules_Data_Movie.Count > 1 Then
            btnDown.Enabled = (order < ModulesManager.Instance.externalScrapersModules_Data_Movie.Count - 1)
            btnUp.Enabled = (order > 0)
        Else
            btnDown.Enabled = False
            btnUp.Enabled = False
        End If
    End Sub

    Private Sub Setup()
        chkEnabled.Text = Master.eLang.GetString(774, "Enabled")
        gbScraperFieldsOpts.Text = Master.eLang.GetString(791, "Scraper Fields - Scraper specific")
        gbScraperOpts.Text = Master.eLang.GetString(1186, "Scraper Options")
        lblApiKey.Text = String.Concat("OMDb API Key", ":")
        lblInfoBottom.Text = String.Format(Master.eLang.GetString(790, "These settings are specific to this module.{0}Please refer to the global settings for more options."), Environment.NewLine)
        lblScraperOrder.Text = Master.eLang.GetString(168, "Scrape Order")
        AddApiKeyHelp(tblScraperOpts, txtApiKey, pbApiKeyInfo)
    End Sub

    ''' <summary>
    ''' Paste button next to the key, step-by-step instructions and the key page as a link that can be opened AND copied
    ''' (shared by the movie and TV settings)
    ''' </summary>
    Friend Shared Sub AddApiKeyHelp(ByVal tblTarget As TableLayoutPanel, ByVal txtKey As TextBox, ByVal pbInfo As PictureBox)
        Dim fntRegular As New Font("Segoe UI", 8.25!, FontStyle.Regular)
        Dim btnPaste As Button = UserActionUI.CreatePasteButton(txtKey, fntRegular)
        Dim lblSteps As New Label With {
            .AutoSize = True,
            .MaximumSize = New Size(410, 0),
            .Font = fntRegular,
            .Margin = New Padding(3, 6, 3, 0),
            .Text = String.Concat(
                "OMDb needs your own API key. It is free:", Environment.NewLine,
                "1. Open this page (click Open, or click Copy and paste it into your browser):")
        }
        Dim rowLink As UserActionUI.LinkRow = UserActionUI.CreateLinkRow(My.Resources.urlApiKey, 250, fntRegular)
        Dim lblSteps2 As New Label With {
            .AutoSize = True,
            .MaximumSize = New Size(410, 0),
            .Font = fntRegular,
            .Margin = New Padding(3, 6, 3, 0),
            .Text = String.Concat(
                "2. Choose FREE (1,000 daily limit), enter your e-mail address and name, write ""Ember Media Manager"" under Use and click Submit.", Environment.NewLine,
                "3. OMDb sends you an e-mail with the key. Click the activation link in that e-mail, otherwise the key doesn't work.", Environment.NewLine,
                "4. Copy the key from the e-mail and click Paste next to the API key field above.", Environment.NewLine,
                "5. Click OK/Apply to save the settings. The key is used for movies and TV shows.")
        }
        tblTarget.SuspendLayout()
        tblTarget.Controls.Remove(pbInfo)
        tblTarget.Controls.Add(btnPaste, 2, 0)
        tblTarget.Controls.Add(pbInfo, 3, 0)
        tblTarget.RowStyles.Clear()
        tblTarget.RowCount = 4
        For i As Integer = 0 To 3
            tblTarget.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        Dim iRow As Integer = 1
        For Each cHelp As Control In New Control() {lblSteps, rowLink, lblSteps2}
            tblTarget.Controls.Add(cHelp, 0, iRow)
            tblTarget.SetColumnSpan(cHelp, 4)
            iRow += 1
        Next
        tblTarget.ResumeLayout(True)
    End Sub

#End Region 'Methods

End Class