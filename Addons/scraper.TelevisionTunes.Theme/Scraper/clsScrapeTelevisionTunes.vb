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
Imports NLog
Imports System.Text.RegularExpressions

Namespace TelevisionTunes

    Public Class Scraper

#Region "Fields"
        Shared logger As Logger = LogManager.GetCurrentClassLogger()
        Private Const _limit As Integer = 20
        Private Const _site As String = "https://televisiontunes.com/"
        Private originaltitle As String
        Private _themelist As New List(Of MediaContainers.MediaFile)

#End Region 'Fields

#Region "Constructors"

        Public Sub New(ByVal sOriginalTitle As String)
            Clear()
            originaltitle = sOriginalTitle
            GetThemes()
        End Sub

#End Region 'Constructors

#Region "Properties"

        Public Property ThemeList() As List(Of MediaContainers.MediaFile)
            Get
                Return _themelist
            End Get
            Set(ByVal value As List(Of MediaContainers.MediaFile))
                _themelist = value
            End Set
        End Property

#End Region 'Properties

#Region "Methods"

        Private Sub Clear()
            _themelist = New List(Of MediaContainers.MediaFile)
        End Sub

        Private Sub GetThemes()
            If String.IsNullOrWhiteSpace(originaltitle) Then Return

            Try
                Dim strTitle As String = originaltitle.Trim
                SearchThemes(strTitle)
                'the website writes "Show - Subtitle" where the title is "Show: Subtitle"
                If _themelist.Count = 0 AndAlso strTitle.Contains(": ") Then SearchThemes(strTitle.Replace(": ", " - "))
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try
        End Sub

        Private Sub SearchThemes(ByVal strTitle As String)
            Dim strHtml As String = DownloadPage(String.Concat(_site, "search?q=", Uri.EscapeDataString(strTitle)))
            If String.IsNullOrEmpty(strHtml) Then Return

            'every theme has its own card, the text up to the next card belongs to it
            Dim cards As String() = Regex.Split(strHtml, "<div\b[^>]*\bclass=""[^""]*\bsong-item-wrap\b[^""]*""[^>]*>", RegexOptions.IgnoreCase)
            'a search for "Friends" also finds "Barney & Friends", so the themes of the show itself come first
            For Each card In cards.Skip(1).OrderBy(Function(f) If(GetCardText(f, "song-title").Equals(strTitle, StringComparison.OrdinalIgnoreCase), 0, 1))
                If _themelist.Count = _limit Then
                    logger.Trace(String.Format("[TelevisionTunes] [SearchThemes] Limit of {0} themes reached ({1} found)", _limit, cards.Length - 1))
                    Exit For
                End If

                'show pages have cards too, but no own page of a theme
                Dim mPage As Match = Regex.Match(card, "<a\b[^>]*\bclass=""song-info""[^>]*\bhref=""(?<URL>[^""]+\.html)""", RegexOptions.IgnoreCase)
                If Not mPage.Success Then Continue For

                Dim strWebURL As String = GetSiteURL(mPage.Groups("URL").Value)
                If String.IsNullOrEmpty(strWebURL) OrElse _themelist.Any(Function(f) f.UrlWebsite = strWebURL) Then Continue For

                Dim strAudioURL As String = GetSiteURL(Regex.Match(HttpUtility.HtmlDecode(card), "playInBar\(\s*'(?<URL>(?:\\.|[^'\\])+?\.mp3)'", RegexOptions.IgnoreCase).Groups("URL").Value.Replace("\'", "'").Replace("\/", "/"))
                If String.IsNullOrEmpty(strAudioURL) Then strAudioURL = GetDownloadURL(strWebURL)
                If String.IsNullOrEmpty(strAudioURL) Then Continue For

                Dim strName As String = GetCardText(card, "song-title")
                Dim strVersion As String = GetCardText(card, "song-version")
                If Not String.IsNullOrEmpty(strVersion) AndAlso Not strVersion.Equals("Main Theme", StringComparison.OrdinalIgnoreCase) Then
                    strName = String.Concat(strName, " - ", strVersion)
                End If

                Dim nTheme As New MediaContainers.MediaFile With {
                    .Scraper = "TelevisionTunes",
                    .Source = "TelevisionTunes",
                    .Title = strName,
                    .UrlWebsite = strWebURL
                }
                nTheme.Streams.AudioStreams.Add(New MediaContainers.MediaFile.AudioStream With {.Codec = Enums.AudioCodec.MP3, .FileExtension = ".mp3", .StreamUrl = strAudioURL})
                _themelist.Add(nTheme)
            Next
        End Sub

        Private Function DownloadPage(ByVal strURL As String) As String
            Using sHTTP As New HTTP
                Return sHTTP.DownloadData(strURL)
            End Using
        End Function

        Private Function GetCardText(ByVal strCard As String, ByVal strClass As String) As String
            Return HttpUtility.HtmlDecode(Regex.Match(strCard, String.Concat("<div class=""", strClass, """>(?<TEXT>.*?)</div>"), RegexOptions.Singleline).Groups("TEXT").Value).Trim
        End Function

        ''' <summary>
        ''' Address of a theme that has no player in the search result
        ''' </summary>
        Private Function GetDownloadURL(ByVal strURL As String) As String
            Dim strHtml As String = DownloadPage(strURL)
            If String.IsNullOrEmpty(strHtml) Then Return String.Empty
            Return GetSiteURL(Regex.Match(strHtml, "<(?:source|audio)\b[^>]*\bsrc=""(?<URL>[^""]+\.mp3)""", RegexOptions.IgnoreCase).Groups("URL").Value)
        End Function

        ''' <summary>
        ''' Full address of a link, or an empty string if it doesn't lead to this website
        ''' </summary>
        Private Function GetSiteURL(ByVal strLink As String) As String
            Dim nUri As Uri = Nothing
            If String.IsNullOrEmpty(strLink) OrElse Not Uri.TryCreate(New Uri(_site), HttpUtility.HtmlDecode(strLink), nUri) Then Return String.Empty
            Return If(nUri.Scheme = Uri.UriSchemeHttps AndAlso nUri.Host = New Uri(_site).Host, nUri.AbsoluteUri, String.Empty)
        End Function

#End Region 'Methods

    End Class

End Namespace

