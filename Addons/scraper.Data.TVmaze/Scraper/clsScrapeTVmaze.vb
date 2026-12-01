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
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports System.Globalization
Imports System.Net
Imports System.Text.RegularExpressions

Namespace TVmazes

    Public Class SearchResults

#Region "Properties"

        Public ReadOnly Property Matches() As New List(Of MediaContainers.TVShow)

#End Region 'Properties

    End Class

    ''' <summary>
    ''' TV show scraper for the free TVmaze API (https://www.tvmaze.com/api).
    ''' No API key is needed. TVmaze data is licensed CC BY-SA.
    ''' </summary>
    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Private Const ApiBase As String = "https://api.tvmaze.com"
        Private Const CacheMinutes As Integer = 30
        'TVmaze allows about 20 calls every 10 seconds per IP
        Private Const MinRequestIntervalMs As Integer = 550

        Private Shared ReadOnly _CacheLock As New Object
        Private Shared ReadOnly _Cache As New Dictionary(Of String, CacheItem)
        Private Shared ReadOnly _RequestLock As New Object
        Private Shared _LastRequest As Date = Date.MinValue

        Friend WithEvents bwTVmaze As New ComponentModel.BackgroundWorker

        Private _SpecialSettings As TVmaze_Data.SpecialSettings
        Private _PosterUrl As String

#End Region 'Fields

#Region "Enumerations"

        Private Enum SearchType
            TVShows = 0
            SearchDetails_TVShow = 1
        End Enum

#End Region 'Enumerations

#Region "Events"

        Public Event SearchInfoDownloaded(ByVal strPoster As String, ByVal sInfo As MediaContainers.TVShow)

        Public Event SearchResultsDownloaded(ByVal mResults As SearchResults)

#End Region 'Events

#Region "Methods"

        Public Sub New(ByVal Settings As TVmaze_Data.SpecialSettings)
            _SpecialSettings = Settings
        End Sub

        Public Sub CancelAsync()
            If bwTVmaze.IsBusy Then bwTVmaze.CancelAsync()

            While bwTVmaze.IsBusy
                Application.DoEvents()
                Threading.Thread.Sleep(50)
            End While
        End Sub

#Region "IDs"

        ''' <summary>
        ''' Returns the TVmaze ID stored in a UniqueidContainer, or -1
        ''' </summary>
        Public Shared Function GetTVmazeId(ByVal UniqueIDs As MediaContainers.UniqueidContainer) As Integer
            If UniqueIDs Is Nothing Then Return -1
            Dim nID = UniqueIDs.Items.FirstOrDefault(Function(f) f.Type = "tvmaze")
            Dim iID As Integer
            If nID IsNot Nothing AndAlso Integer.TryParse(nID.Value, iID) AndAlso iID > 0 Then Return iID
            Return -1
        End Function

        ''' <summary>
        ''' Finds the TVmaze show ID by a stored TVmaze ID, TVDB ID or IMDB ID (in this order)
        ''' </summary>
        Public Function GetTVmazeIdByUniqueIDs(ByVal UniqueIDs As MediaContainers.UniqueidContainer) As Integer
            Dim iID As Integer = GetTVmazeId(UniqueIDs)
            If iID > 0 Then Return iID
            If UniqueIDs Is Nothing Then Return -1

            If UniqueIDs.TVDbIdSpecified Then
                iID = GetTVmazeIdByLookup("thetvdb", UniqueIDs.TVDbId.ToString)
                If iID > 0 Then Return iID
            End If
            If UniqueIDs.IMDbIdSpecified Then
                iID = GetTVmazeIdByLookup("imdb", UniqueIDs.IMDbId)
                If iID > 0 Then Return iID
            End If
            Return -1
        End Function

        Private Function GetTVmazeIdByLookup(ByVal strSource As String, ByVal strValue As String) As Integer
            If String.IsNullOrEmpty(strValue) Then Return -1
            Dim jShow As JToken = GetJson(String.Format("/lookup/shows?{0}={1}", strSource, Uri.EscapeDataString(strValue)))
            If jShow Is Nothing Then Return -1
            Return GetInt(jShow("id"))
        End Function

#End Region 'IDs

#Region "Search"

        Public Function GetSearchTVShowInfo(ByVal sShowName As String, ByRef oDBTV As Database.DBElement, ByVal iType As Enums.ScrapeType, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.TVShow
            Dim r As SearchResults = SearchTVShowByName(sShowName)
            If r Is Nothing Then Return Nothing

            Select Case iType
                Case Enums.ScrapeType.AllAsk, Enums.ScrapeType.FilterAsk, Enums.ScrapeType.MarkedAsk, Enums.ScrapeType.MissingAsk, Enums.ScrapeType.NewAsk, Enums.ScrapeType.SelectedAsk, Enums.ScrapeType.SingleField
                    If r.Matches.Count = 1 Then
                        Return GetTVShowInfo(GetTVmazeId(r.Matches.Item(0).UniqueIDs).ToString, ScrapeModifiers, FilteredOptions, False)
                    Else
                        Using dlgSearch As New dlgTVmazeSearchResults(_SpecialSettings, Me)
                            If dlgSearch.ShowDialog(r, sShowName, oDBTV.ShowPath) = DialogResult.OK Then
                                Dim iID As Integer = GetTVmazeId(dlgSearch.Result.UniqueIDs)
                                If iID > 0 Then
                                    Return GetTVShowInfo(iID.ToString, ScrapeModifiers, FilteredOptions, False)
                                End If
                            End If
                        End Using
                    End If

                Case Enums.ScrapeType.AllSkip, Enums.ScrapeType.FilterSkip, Enums.ScrapeType.MarkedSkip, Enums.ScrapeType.MissingSkip, Enums.ScrapeType.NewSkip, Enums.ScrapeType.SelectedSkip
                    If r.Matches.Count = 1 Then
                        Return GetTVShowInfo(GetTVmazeId(r.Matches.Item(0).UniqueIDs).ToString, ScrapeModifiers, FilteredOptions, False)
                    End If

                Case Enums.ScrapeType.AllAuto, Enums.ScrapeType.FilterAuto, Enums.ScrapeType.MarkedAuto, Enums.ScrapeType.MissingAuto, Enums.ScrapeType.NewAuto, Enums.ScrapeType.SelectedAuto, Enums.ScrapeType.SingleScrape
                    If r.Matches.Count > 0 Then
                        Return GetTVShowInfo(GetTVmazeId(r.Matches.Item(0).UniqueIDs).ToString, ScrapeModifiers, FilteredOptions, False)
                    End If
            End Select

            Return Nothing
        End Function

        Private Function SearchTVShowByName(ByVal sShow As String) As SearchResults
            If String.IsNullOrEmpty(sShow) Then Return New SearchResults
            Dim R As New SearchResults

            Dim jResults As JArray = TryCast(GetJson(String.Concat("/search/shows?q=", Uri.EscapeDataString(sShow))), JArray)
            If jResults Is Nothing Then Return R

            For Each jResult As JToken In jResults
                Dim jShow As JToken = jResult("show")
                If jShow Is Nothing Then Continue For
                Dim iID As Integer = GetInt(jShow("id"))
                Dim strTitle As String = GetString(jShow("name"))
                If iID < 1 OrElse String.IsNullOrEmpty(strTitle) Then Continue For

                Dim strPremiered As String = GetString(jShow("premiered"))
                Dim nShow As New MediaContainers.TVShow With {
                    .Premiered = If(strPremiered.Length >= 4, strPremiered.Substring(0, 4), String.Empty),
                    .Title = strTitle
                }
                nShow.UniqueIDs.Add("tvmaze", iID.ToString)
                Dim iTVDbId As Integer = GetInt(jShow.SelectToken("externals.thetvdb"))
                If iTVDbId > 0 Then nShow.UniqueIDs.TVDbId = iTVDbId
                Dim strIMDbId As String = GetString(jShow.SelectToken("externals.imdb"))
                If Not String.IsNullOrEmpty(strIMDbId) Then nShow.UniqueIDs.IMDbId = strIMDbId
                R.Matches.Add(nShow)
            Next

            Return R
        End Function

#End Region 'Search

#Region "TV Show"

        ''' <summary>
        ''' Scrapes a TV show
        ''' </summary>
        ''' <param name="strId">TVmaze ID, or an IMDB ID starting with "tt"</param>
        Public Function GetTVShowInfo(ByVal strId As String, ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal FilteredOptions As Structures.ScrapeOptions, ByVal GetPoster As Boolean) As MediaContainers.TVShow
            If String.IsNullOrEmpty(strId) Then Return Nothing

            Dim intShowId As Integer = -1
            If strId.StartsWith("tt") Then
                intShowId = GetTVmazeIdByLookup("imdb", strId)
            ElseIf Not Integer.TryParse(strId, intShowId) Then
                intShowId = -1
            End If
            If intShowId < 1 Then Return Nothing

            If bwTVmaze.CancellationPending Then Return Nothing

            Dim jShow As JToken = GetJson(String.Format("/shows/{0}?embed=cast", intShowId))
            If jShow Is Nothing Then
                _Logger.Warn(String.Format("[TVmaze] [GetTVShowInfo] No data for TVmaze ID {0}", intShowId))
                Return Nothing
            End If

            Dim nTVShow As New MediaContainers.TVShow
            nTVShow.Scrapersource = "TVMAZE"
            nTVShow.UniqueIDs.Add("tvmaze", intShowId.ToString)
            Dim iTVDbId As Integer = GetInt(jShow.SelectToken("externals.thetvdb"))
            If iTVDbId > 0 Then nTVShow.UniqueIDs.TVDbId = iTVDbId
            Dim strIMDbId As String = GetString(jShow.SelectToken("externals.imdb"))
            If Not String.IsNullOrEmpty(strIMDbId) Then nTVShow.UniqueIDs.IMDbId = strIMDbId

            Dim lstCast As List(Of MediaContainers.Person) = GetCast(jShow.SelectToken("_embedded.cast"))

            'Actors
            If FilteredOptions.bMainActors Then
                nTVShow.Actors.AddRange(lstCast)
            End If

            'EpisodeGuideURL
            If FilteredOptions.bMainEpisodeGuide Then
                nTVShow.EpisodeGuide.URL = String.Format("{0}/shows/{1}/episodes", ApiBase, intShowId)
            End If

            'Genres
            If FilteredOptions.bMainGenres Then
                Dim jGenres As JArray = TryCast(jShow("genres"), JArray)
                If jGenres IsNot Nothing Then
                    For Each jGenre As JToken In jGenres
                        Dim strGenre As String = GetString(jGenre)
                        If Not String.IsNullOrEmpty(strGenre) Then nTVShow.Genres.Add(strGenre)
                    Next
                End If
            End If

            'MPAA: not provided by TVmaze

            'Plot
            If FilteredOptions.bMainPlot Then
                nTVShow.Plot = CleanHtml(GetString(jShow("summary")))
            End If

            'Poster (only for the search results dialog)
            If GetPoster Then
                _PosterUrl = GetString(jShow.SelectToken("image.original"))
                If String.IsNullOrEmpty(_PosterUrl) Then _PosterUrl = GetString(jShow.SelectToken("image.medium"))
            End If

            'Premiered
            If FilteredOptions.bMainPremiered Then
                nTVShow.Premiered = GetString(jShow("premiered"))
            End If

            'Rating
            If FilteredOptions.bMainRating Then
                Dim dblRating As Double = GetDouble(jShow.SelectToken("rating.average"))
                If dblRating > 0 Then
                    nTVShow.Ratings.Add(New MediaContainers.RatingDetails With {
                                        .Max = 10,
                                        .Type = "tvmaze",
                                        .Value = dblRating,
                                        .Votes = 0
                                        })
                End If
            End If

            'Runtime
            If FilteredOptions.bMainRuntime Then
                Dim iRuntime As Integer = GetInt(jShow("runtime"))
                If iRuntime < 1 Then iRuntime = GetInt(jShow("averageRuntime"))
                If iRuntime > 0 Then nTVShow.Runtime = iRuntime.ToString
            End If

            'Status
            If FilteredOptions.bMainStatus Then
                nTVShow.Status = GetString(jShow("status"))
            End If

            'Studios
            If FilteredOptions.bMainStudios Then
                Dim strNetwork As String = GetString(jShow.SelectToken("network.name"))
                If String.IsNullOrEmpty(strNetwork) Then strNetwork = GetString(jShow.SelectToken("webChannel.name"))
                If Not String.IsNullOrEmpty(strNetwork) Then nTVShow.Studios.Add(strNetwork)
            End If

            'Title
            If FilteredOptions.bMainTitle Then
                nTVShow.Title = GetString(jShow("name"))
            End If

            'OriginalLanguage (language name, e.g. "English")
            nTVShow.OriginalLanguage = GetString(jShow("language"))

            If bwTVmaze.CancellationPending Then Return Nothing

            'Seasons and Episodes
            If ScrapeModifiers.withSeasons OrElse ScrapeModifiers.withEpisodes Then
                Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(intShowId)
                If lstEpisodes IsNot Nothing Then
                    For Each aEpisode As EpisodeEntry In lstEpisodes.OrderBy(Function(f) f.Season).ThenBy(Function(f) f.Episode)
                        If ScrapeModifiers.withSeasons Then
                            If Not nTVShow.KnownSeasons.Any(Function(f) f.Season = aEpisode.Season) Then
                                nTVShow.KnownSeasons.Add(New MediaContainers.SeasonDetails With {.Season = aEpisode.Season})
                            End If
                        End If
                        If ScrapeModifiers.withEpisodes Then
                            nTVShow.KnownEpisodes.Add(BuildEpisode(aEpisode, lstCast, FilteredOptions, False))
                        End If
                    Next
                End If
            End If

            Return nTVShow
        End Function

        Private Function GetCast(ByVal jCast As JToken) As List(Of MediaContainers.Person)
            Dim lstCast As New List(Of MediaContainers.Person)
            Dim jArr As JArray = TryCast(jCast, JArray)
            If jArr Is Nothing Then Return lstCast

            Dim iOrder As Integer = 0
            For Each jMember As JToken In jArr
                Dim strName As String = GetString(jMember.SelectToken("person.name"))
                If String.IsNullOrEmpty(strName) Then Continue For
                Dim strImage As String = GetString(jMember.SelectToken("person.image.original"))
                If String.IsNullOrEmpty(strImage) Then strImage = GetString(jMember.SelectToken("character.image.original"))
                lstCast.Add(New MediaContainers.Person With {
                            .Name = strName,
                            .Order = iOrder,
                            .Role = GetString(jMember.SelectToken("character.name")),
                            .URLOriginal = strImage
                            })
                iOrder += 1
            Next
            Return lstCast
        End Function

#End Region 'TV Show

#Region "Episodes"

        ''' <summary>
        ''' Scrapes one episode by season and episode number in the given ordering
        ''' </summary>
        Public Function GetTVEpisodeInfo(ByVal intShowId As Integer, ByVal SeasonNumber As Integer, ByVal EpisodeNumber As Integer, ByVal tEpisodeOrdering As Enums.EpisodeOrdering, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Try
                Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(intShowId)
                If lstEpisodes Is Nothing Then Return Nothing

                Dim EpisodeInfo As EpisodeEntry = Nothing
                Select Case tEpisodeOrdering
                    Case Enums.EpisodeOrdering.Absolute
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.Absolute = EpisodeNumber)
                    Case Enums.EpisodeOrdering.DVD
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.EpisodeDVD = EpisodeNumber AndAlso f.SeasonDVD = SeasonNumber)
                    Case Else
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.Episode = EpisodeNumber AndAlso f.Season = SeasonNumber)
                End Select

                If EpisodeInfo Is Nothing Then Return Nothing
                Return BuildEpisode(EpisodeInfo, GetShowCast(intShowId), FilteredOptions, True)
            Catch ex As Exception
                _Logger.Error(ex, String.Concat("[TVmaze] Can't get information for TV show with TVmaze ID: ", intShowId))
                Return Nothing
            End Try
        End Function

        ''' <summary>
        ''' Scrapes one episode by its aired date
        ''' </summary>
        Public Function GetTVEpisodeInfo(ByVal intShowId As Integer, ByVal aired As String, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Dim dAired As Date
            If Not Date.TryParse(aired, dAired) Then Return Nothing
            Dim strAired As String = dAired.ToString("yyyy-MM-dd")

            Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(intShowId)
            If lstEpisodes Is Nothing Then Return Nothing

            Dim lstMatches = lstEpisodes.Where(Function(f) f.Aired = strAired).ToList
            If lstMatches.Count = 1 Then
                Return BuildEpisode(lstMatches(0), GetShowCast(intShowId), FilteredOptions, True)
            End If
            Return Nothing
        End Function

        Private Function GetShowCast(ByVal intShowId As Integer) As List(Of MediaContainers.Person)
            Dim jShow As JToken = GetJson(String.Format("/shows/{0}?embed=cast", intShowId))
            If jShow Is Nothing Then Return New List(Of MediaContainers.Person)
            Return GetCast(jShow.SelectToken("_embedded.cast"))
        End Function

        ''' <summary>
        ''' Loads all episodes of a show (incl. specials as season 0) and adds absolute and DVD numbering
        ''' </summary>
        Private Function GetEpisodeList(ByVal intShowId As Integer) As List(Of EpisodeEntry)
            Dim jEpisodes As JArray = TryCast(GetJson(String.Format("/shows/{0}/episodes?specials=1", intShowId)), JArray)
            If jEpisodes Is Nothing Then Return Nothing

            Dim lstEpisodes As New List(Of EpisodeEntry)
            Dim lstSpecials As New List(Of EpisodeEntry)

            For Each jEpisode As JToken In jEpisodes
                Dim nEntry As New EpisodeEntry With {
                    .Json = jEpisode,
                    .Id = GetInt(jEpisode("id")),
                    .Aired = GetString(jEpisode("airdate"))
                }
                Dim iNumber As Integer = GetInt(jEpisode("number"))
                Dim iSeason As Integer = GetInt(jEpisode("season"))
                If iNumber > 0 AndAlso iSeason > 0 Then
                    nEntry.Season = iSeason
                    nEntry.Episode = iNumber
                    lstEpisodes.Add(nEntry)
                Else
                    lstSpecials.Add(nEntry)
                End If
            Next

            'Absolute numbering (regular episodes only)
            Dim iAbsolute As Integer = 1
            For Each nEntry As EpisodeEntry In lstEpisodes.OrderBy(Function(f) f.Season).ThenBy(Function(f) f.Episode)
                nEntry.Absolute = iAbsolute
                iAbsolute += 1
            Next

            'Specials go to season 0, numbered by air date
            Dim iSpecial As Integer = 1
            For Each nEntry As EpisodeEntry In lstSpecials.OrderBy(Function(f) If(String.IsNullOrEmpty(f.Aired), "9999-99-99", f.Aired)).ThenBy(Function(f) f.Id)
                nEntry.Season = 0
                nEntry.Episode = iSpecial
                iSpecial += 1
                lstEpisodes.Add(nEntry)
            Next

            'DVD numbering from a TVmaze "alternate list" marked as DVD release
            Dim bHasDVDOrder As Boolean = False
            Dim jLists As JArray = TryCast(GetJson(String.Format("/shows/{0}/alternatelists", intShowId)), JArray)
            If jLists IsNot Nothing Then
                Dim jDVDList As JToken = jLists.FirstOrDefault(Function(f) GetBool(f("dvd_release")))
                If jDVDList IsNot Nothing Then
                    Dim jAlternate As JArray = TryCast(GetJson(String.Format("/alternatelists/{0}/alternateepisodes?embed=episodes", GetInt(jDVDList("id")))), JArray)
                    If jAlternate IsNot Nothing Then
                        For Each jAltEpisode As JToken In jAlternate
                            Dim jOriginal As JToken = jAltEpisode.SelectToken("_embedded.episodes[0]")
                            If jOriginal Is Nothing Then Continue For
                            Dim iOriginalId As Integer = GetInt(jOriginal("id"))
                            Dim nEntry As EpisodeEntry = lstEpisodes.FirstOrDefault(Function(f) f.Id = iOriginalId)
                            Dim iSeasonDVD As Integer = GetInt(jAltEpisode("season"))
                            Dim iEpisodeDVD As Integer = GetInt(jAltEpisode("number"))
                            If nEntry IsNot Nothing AndAlso iSeasonDVD > -1 AndAlso iEpisodeDVD > 0 Then
                                nEntry.SeasonDVD = iSeasonDVD
                                nEntry.EpisodeDVD = iEpisodeDVD
                                bHasDVDOrder = True
                            End If
                        Next
                    End If
                End If
            End If

            If Not bHasDVDOrder Then
                'TVmaze has no DVD order for this show: use the aired order, which matches the DVD order for most shows
                For Each nEntry As EpisodeEntry In lstEpisodes
                    nEntry.SeasonDVD = nEntry.Season
                    nEntry.EpisodeDVD = nEntry.Episode
                Next
            End If

            Return lstEpisodes
        End Function

        Private Function BuildEpisode(ByVal EpisodeInfo As EpisodeEntry, ByVal lstCast As List(Of MediaContainers.Person), ByVal FilteredOptions As Structures.ScrapeOptions, ByVal bWithGuests As Boolean) As MediaContainers.EpisodeDetails
            Dim jEpisode As JToken = EpisodeInfo.Json
            Dim nEpisode As New MediaContainers.EpisodeDetails

            nEpisode.Scrapersource = "TVMAZE"
            If EpisodeInfo.Id > 0 Then nEpisode.UniqueIDs.Add("tvmaze", EpisodeInfo.Id.ToString)

            nEpisode.Season = EpisodeInfo.Season
            nEpisode.Episode = EpisodeInfo.Episode
            If EpisodeInfo.Absolute > 0 Then nEpisode.EpisodeAbsolute = EpisodeInfo.Absolute
            If EpisodeInfo.SeasonDVD > -1 AndAlso EpisodeInfo.EpisodeDVD > 0 Then
                nEpisode.SeasonDVD = EpisodeInfo.SeasonDVD
                nEpisode.EpisodeDVD = EpisodeInfo.EpisodeDVD
            End If

            'Actors (the show's main cast)
            If FilteredOptions.bEpisodeActors AndAlso lstCast IsNot Nothing Then
                nEpisode.Actors.AddRange(lstCast)
            End If

            'Aired
            If FilteredOptions.bEpisodeAired Then
                nEpisode.Aired = EpisodeInfo.Aired
            End If

            'Plot
            If FilteredOptions.bEpisodePlot Then
                nEpisode.Plot = CleanHtml(GetString(jEpisode("summary")))
            End If

            'Rating
            If FilteredOptions.bEpisodeRating Then
                Dim dblRating As Double = GetDouble(jEpisode.SelectToken("rating.average"))
                If dblRating > 0 Then
                    nEpisode.Ratings.Add(New MediaContainers.RatingDetails With {
                                         .Max = 10,
                                         .Type = "tvmaze",
                                         .Value = dblRating,
                                         .Votes = 0
                                         })
                End If
            End If

            'Runtime
            Dim iRuntime As Integer = GetInt(jEpisode("runtime"))
            If iRuntime > 0 Then nEpisode.Runtime = iRuntime.ToString

            'ThumbPoster
            Dim strThumb As String = GetString(jEpisode.SelectToken("image.original"))
            If Not String.IsNullOrEmpty(strThumb) Then
                nEpisode.ThumbPoster.URLOriginal = strThumb
            End If

            'Title
            If FilteredOptions.bEpisodeTitle Then
                nEpisode.Title = GetString(jEpisode("name"))
            End If

            'Guest stars, directors and writers need one extra call each per episode,
            'so they are only loaded when a single episode is scraped
            If bWithGuests AndAlso EpisodeInfo.Id > 0 Then
                If FilteredOptions.bEpisodeGuestStars Then
                    Dim jGuests As JArray = TryCast(GetJson(String.Format("/episodes/{0}/guestcast", EpisodeInfo.Id)), JArray)
                    If jGuests IsNot Nothing Then
                        For Each jGuest As JToken In jGuests
                            Dim strName As String = GetString(jGuest.SelectToken("person.name"))
                            If String.IsNullOrEmpty(strName) Then Continue For
                            nEpisode.GuestStars.Add(New MediaContainers.Person With {
                                                    .Name = strName,
                                                    .Role = GetString(jGuest.SelectToken("character.name")),
                                                    .URLOriginal = GetString(jGuest.SelectToken("person.image.original"))
                                                    })
                        Next
                    End If
                End If

                If FilteredOptions.bEpisodeDirectors OrElse FilteredOptions.bEpisodeCredits Then
                    Dim jCrew As JArray = TryCast(GetJson(String.Format("/episodes/{0}/guestcrew", EpisodeInfo.Id)), JArray)
                    If jCrew IsNot Nothing Then
                        For Each jMember As JToken In jCrew
                            Dim strName As String = GetString(jMember.SelectToken("person.name"))
                            Dim strType As String = GetString(jMember("guestCrewType"))
                            If String.IsNullOrEmpty(strName) Then Continue For
                            If FilteredOptions.bEpisodeDirectors AndAlso strType.Equals("Director", StringComparison.OrdinalIgnoreCase) Then
                                If Not nEpisode.Directors.Contains(strName) Then nEpisode.Directors.Add(strName)
                            ElseIf FilteredOptions.bEpisodeCredits AndAlso strType.IndexOf("Writ", StringComparison.OrdinalIgnoreCase) >= 0 Then
                                If Not nEpisode.Credits.Contains(strName) Then nEpisode.Credits.Add(strName)
                            End If
                        Next
                    End If
                End If
            End If

            Return nEpisode
        End Function

#End Region 'Episodes

#Region "Async (search dialog)"

        Public Sub SearchTVShowAsync(ByVal sShow As String, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef FilteredOptions As Structures.ScrapeOptions)
            If Not bwTVmaze.IsBusy Then
                bwTVmaze.WorkerReportsProgress = False
                bwTVmaze.WorkerSupportsCancellation = True
                bwTVmaze.RunWorkerAsync(New Arguments With {.Search = SearchType.TVShows,
                  .Parameter = sShow, .FilteredOptions = FilteredOptions, .ScrapeModifiers = ScrapeModifiers})
            End If
        End Sub

        Public Sub GetSearchTVShowInfoAsync(ByVal strId As String, ByVal Show As MediaContainers.TVShow, ByVal FilteredOptions As Structures.ScrapeOptions)
            If Not bwTVmaze.IsBusy Then
                bwTVmaze.WorkerReportsProgress = False
                bwTVmaze.WorkerSupportsCancellation = True
                bwTVmaze.RunWorkerAsync(New Arguments With {.Search = SearchType.SearchDetails_TVShow,
                  .Parameter = strId, .TVShow = Show, .FilteredOptions = FilteredOptions})
            End If
        End Sub

        Private Sub bwTVmaze_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwTVmaze.DoWork
            Dim Args As Arguments = DirectCast(e.Argument, Arguments)
            Select Case Args.Search
                Case SearchType.TVShows
                    Dim r As SearchResults = SearchTVShowByName(Args.Parameter)
                    e.Result = New Results With {.ResultType = SearchType.TVShows, .Result = r}
                Case SearchType.SearchDetails_TVShow
                    Dim r As MediaContainers.TVShow = GetTVShowInfo(Args.Parameter, Args.ScrapeModifiers, Args.FilteredOptions, True)
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_TVShow, .Result = r}
            End Select
        End Sub

        Private Sub bwTVmaze_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwTVmaze.RunWorkerCompleted
            If e.Error IsNot Nothing OrElse e.Result Is Nothing Then Return
            Dim Res As Results = DirectCast(e.Result, Results)
            Select Case Res.ResultType
                Case SearchType.TVShows
                    RaiseEvent SearchResultsDownloaded(DirectCast(Res.Result, SearchResults))
                Case SearchType.SearchDetails_TVShow
                    RaiseEvent SearchInfoDownloaded(_PosterUrl, DirectCast(Res.Result, MediaContainers.TVShow))
            End Select
        End Sub

#End Region 'Async (search dialog)

#Region "Helpers"

        ''' <summary>
        ''' GETs a TVmaze API path and parses the JSON. Results are cached for a while and
        ''' requests are spaced out to stay inside the TVmaze rate limit.
        ''' Returns Nothing if the item does not exist or the request failed.
        ''' </summary>
        Private Shared Function GetJson(ByVal strPath As String) As JToken
            Dim strURL As String = String.Concat(ApiBase, strPath)

            SyncLock _CacheLock
                Dim cItem As CacheItem = Nothing
                If _Cache.TryGetValue(strURL, cItem) AndAlso cItem.Expires > Date.Now Then
                    Return ParseJson(cItem.Content)
                End If
            End SyncLock

            Dim strContent As String = Nothing
            Dim bCacheable As Boolean = False
            For iTry As Integer = 1 To 4
                SyncLock _RequestLock
                    Dim tWait As TimeSpan = _LastRequest.AddMilliseconds(MinRequestIntervalMs) - Date.Now
                    If tWait > TimeSpan.Zero Then Threading.Thread.Sleep(tWait)
                    _LastRequest = Date.Now
                End SyncLock

                Try
                    Using wc As New WebClient
                        wc.Encoding = System.Text.Encoding.UTF8
                        wc.Headers.Add(HttpRequestHeader.UserAgent, "EmberMediaManager")
                        wc.Headers.Add(HttpRequestHeader.Accept, "application/json")
                        strContent = wc.DownloadString(strURL)
                    End Using
                    bCacheable = True
                    Exit For
                Catch ex As WebException
                    Dim hResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
                    If hResponse IsNot Nothing AndAlso hResponse.StatusCode = HttpStatusCode.NotFound Then
                        'item does not exist (e.g. lookup without match)
                        strContent = Nothing
                        bCacheable = True
                        Exit For
                    ElseIf hResponse IsNot Nothing AndAlso CInt(hResponse.StatusCode) = 429 Then
                        'rate limit reached: wait and try again
                        _Logger.Info(String.Format("[TVmaze] Rate limit reached, waiting ({0})", strURL))
                        Threading.Thread.Sleep(2500 * iTry)
                    Else
                        _Logger.Error(ex, String.Format("[TVmaze] Request failed: {0}", strURL))
                        Return Nothing
                    End If
                Catch ex As Exception
                    _Logger.Error(ex, String.Format("[TVmaze] Request failed: {0}", strURL))
                    Return Nothing
                End Try
            Next

            If bCacheable Then
                SyncLock _CacheLock
                    _Cache(strURL) = New CacheItem With {.Content = strContent, .Expires = Date.Now.AddMinutes(CacheMinutes)}
                End SyncLock
            End If

            Return ParseJson(strContent)
        End Function

        Private Shared Function ParseJson(ByVal strContent As String) As JToken
            If String.IsNullOrEmpty(strContent) Then Return Nothing
            Try
                'keep dates as plain strings (yyyy-MM-dd), don't convert them to local date formats
                Using sReader As New IO.StringReader(strContent)
                    Dim jReader As New JsonTextReader(sReader)
                    jReader.DateParseHandling = DateParseHandling.None
                    Return JToken.ReadFrom(jReader)
                End Using
            Catch ex As Exception
                _Logger.Error(ex, "[TVmaze] Invalid JSON")
                Return Nothing
            End Try
        End Function

        Private Shared Function GetString(ByVal jToken As JToken) As String
            If jToken Is Nothing OrElse jToken.Type = JTokenType.Null OrElse jToken.Type = JTokenType.Undefined Then Return String.Empty
            Dim jValue As JValue = TryCast(jToken, JValue)
            If jValue Is Nothing OrElse jValue.Value Is Nothing Then Return String.Empty
            Return Convert.ToString(jValue.Value, CultureInfo.InvariantCulture).Trim
        End Function

        Private Shared Function GetInt(ByVal jToken As JToken) As Integer
            Dim iValue As Integer
            If Integer.TryParse(GetString(jToken), NumberStyles.Integer, CultureInfo.InvariantCulture, iValue) Then Return iValue
            Return -1
        End Function

        Private Shared Function GetDouble(ByVal jToken As JToken) As Double
            Dim dblValue As Double
            If Double.TryParse(GetString(jToken), NumberStyles.Float, CultureInfo.InvariantCulture, dblValue) Then Return dblValue
            Return -1
        End Function

        Private Shared Function GetBool(ByVal jToken As JToken) As Boolean
            Return GetString(jToken).Equals("true", StringComparison.OrdinalIgnoreCase)
        End Function

        Private Shared Function CleanHtml(ByVal strHtml As String) As String
            If String.IsNullOrEmpty(strHtml) Then Return String.Empty
            Dim strText As String = Regex.Replace(strHtml, "<br\s*/?>|</p>\s*<p>", Environment.NewLine, RegexOptions.IgnoreCase)
            strText = Regex.Replace(strText, "<[^>]+>", String.Empty)
            Return WebUtility.HtmlDecode(strText).Trim
        End Function

#End Region 'Helpers

#End Region 'Methods

#Region "Nested Types"

        Private Class CacheItem
            Public Content As String
            Public Expires As Date
        End Class

        Private Class EpisodeEntry
            Public Json As JToken
            Public Id As Integer = -1
            Public Aired As String = String.Empty
            Public Season As Integer = -1
            Public Episode As Integer = -1
            Public Absolute As Integer = -1
            Public SeasonDVD As Integer = -1
            Public EpisodeDVD As Integer = -1
        End Class

        Private Structure Arguments

#Region "Fields"

            Dim FilteredOptions As Structures.ScrapeOptions
            Dim Parameter As String
            Dim ScrapeModifiers As Structures.ScrapeModifiers
            Dim Search As SearchType
            Dim TVShow As MediaContainers.TVShow

#End Region 'Fields

        End Structure

        Private Structure Results

#Region "Fields"

            Dim Result As Object
            Dim ResultType As SearchType

#End Region 'Fields

        End Structure

#End Region 'Nested Types

    End Class

End Namespace
