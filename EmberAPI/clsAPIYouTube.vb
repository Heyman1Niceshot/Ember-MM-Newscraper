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

Imports NLog
Imports Newtonsoft.Json.Linq
Imports System.IO
Imports System.Runtime.CompilerServices
Imports System.Text.RegularExpressions
Imports System.Web
Imports System.Threading.Tasks

'The InternalsVisibleTo is required for unit testing the friend methods
<Assembly: InternalsVisibleTo("EmberAPI_Test")>

Namespace YouTube

    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

#End Region 'Fields

#Region "Methods"

        Private Shared Function ConvertAudioBitrate(ByVal bitrate As Integer) As Enums.AudioBitrate
            'yt-dlp reports measured bitrates (e.g. 129.5), so map to the nearest known step
            If bitrate <= 0 Then Return Enums.AudioBitrate.UNKNOWN
            If bitrate < 56 Then Return Enums.AudioBitrate.Q48kbps
            If bitrate < 96 Then Return Enums.AudioBitrate.Q64kbps
            If bitrate < 160 Then Return Enums.AudioBitrate.Q128kbps
            If bitrate < 224 Then Return Enums.AudioBitrate.Q192kbps
            If bitrate < 320 Then Return Enums.AudioBitrate.Q256kbps
            If bitrate < 448 Then Return Enums.AudioBitrate.Q384kbps
            Return Enums.AudioBitrate.Q512kbps
        End Function

        Private Shared Function ConvertAudioCodec(ByVal codec As String) As Enums.AudioCodec
            If String.IsNullOrEmpty(codec) Then Return Enums.AudioCodec.UNKNOWN
            Dim strCodec As String = codec.ToLower
            If strCodec.StartsWith("mp4a") OrElse strCodec = "aac" Then Return Enums.AudioCodec.AAC
            If strCodec.StartsWith("opus") Then Return Enums.AudioCodec.Opus
            If strCodec.StartsWith("vorbis") Then Return Enums.AudioCodec.Vorbis
            If strCodec.StartsWith("mp3") Then Return Enums.AudioCodec.MP3
            Return Enums.AudioCodec.UNKNOWN
        End Function

        Public Shared Function GetVideoDetails(ByVal videoIdOrUrl As String) As MediaContainers.MediaFile
            If String.IsNullOrEmpty(videoIdOrUrl) Then Return Nothing

            Dim strVideoId As String = String.Empty
            If UrlUtils.IsYouTubeUrl(videoIdOrUrl) Then
                UrlUtils.GetVideoIDFromURL(videoIdOrUrl, strVideoId)
            Else
                strVideoId = videoIdOrUrl
            End If

            Try
                Dim jInfo As JObject = YtDlp.GetInfo(strVideoId)
                If jInfo IsNot Nothing Then
                    Dim lstFormats As New List(Of YtFormat)
                    Dim jFormats = TryCast(jInfo("formats"), JArray)
                    If jFormats IsNot Nothing Then
                        For Each jFormat As JToken In jFormats
                            Dim strFormatId As String = jFormat.Value(Of String)("format_id")
                            Dim strProtocol As String = If(jFormat.Value(Of String)("protocol"), String.Empty)
                            If String.IsNullOrEmpty(strFormatId) OrElse Not strProtocol.StartsWith("http") Then Continue For
                            'multi-language/DRC variants are named like "251-1" or "140-drc": the itag is the part before "-"
                            Dim iItag As Integer
                            If Not Integer.TryParse(strFormatId.Split("-"c)(0), iItag) Then Continue For
                            'keep the plain itag if it exists, otherwise the first variant
                            Dim tExisting = lstFormats.FirstOrDefault(Function(f) f.Itag = iItag)
                            If tExisting IsNot Nothing Then
                                If Not strFormatId.Contains("-") AndAlso tExisting.FormatId.Contains("-") Then lstFormats.Remove(tExisting) Else Continue For
                            End If
                            Dim strVCodec As String = If(jFormat.Value(Of String)("vcodec"), "none")
                            Dim strACodec As String = If(jFormat.Value(Of String)("acodec"), "none")
                            Dim dblAbr As Double = 0
                            Dim jAbr = jFormat("abr")
                            If jAbr IsNot Nothing AndAlso jAbr.Type <> JTokenType.Null Then dblAbr = jAbr.Value(Of Double)()
                            lstFormats.Add(New YtFormat With {
                                           .AudioBitrate = CInt(Math.Round(dblAbr)),
                                           .AudioCodec = ConvertAudioCodec(strACodec),
                                           .FileExtension = String.Concat(".", jFormat.Value(Of String)("ext")),
                                           .FormatId = strFormatId,
                                           .IsAdaptive = strVCodec = "none" OrElse strACodec = "none",
                                           .Itag = iItag,
                                           .Uri = YtDlp.BuildStreamUrl(strVideoId, strFormatId)
                                           })
                        Next
                    End If
                    Dim nStreams = SetInformationByITag(lstFormats)
                    If nStreams IsNot Nothing AndAlso nStreams.HasStreams Then
                        Dim iDuration As Integer = 0
                        Dim jDuration = jInfo("duration")
                        If jDuration IsNot Nothing AndAlso jDuration.Type <> JTokenType.Null Then iDuration = CInt(Math.Round(jDuration.Value(Of Double)()))
                        Return New MediaContainers.MediaFile With {
                            .Duration = StringUtils.SecondsToDuration(iDuration.ToString),
                            .Source = "YouTube",
                            .Streams = nStreams,
                            .Title = If(jInfo.Value(Of String)("title"), String.Empty),
                            .UrlForNfo = String.Concat("http://www.youtube.com/watch?v=", strVideoId),
                            .UrlWebsite = String.Concat("http://www.youtube.com/watch?v=", strVideoId)
                        }
                    End If
                End If
            Catch ex As Exception
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try
            Return Nothing
        End Function

        'Private Shared Function GetVideoInfo(ByVal videoID As String) As VideoInfo
        '    If String.IsNullOrEmpty(videoID) Then Return Nothing
        '    Dim sHTTP As New HTTP
        '    Dim rawResult As String = HttpUtility.UrlDecode(sHTTP.DownloadData(String.Concat("https://www.youtube.com/get_video_info?&video_id=", videoID)))
        '    rawResult = Regex.Match(rawResult, "{.*}").Value
        '    rawResult = Regex.Replace(rawResult, "\u0026", "&")
        '    Dim videoInfo = JsonConvert.DeserializeObject(Of VideoInfo)(rawResult)
        '    Return videoInfo
        'End Function
        ''' <summary>
        ''' Search for the given string on YouTube
        ''' </summary>
        ''' <param name="searchString"><c>String</c> to search for</param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Public Shared Function SearchOnYouTube(ByVal searchString As String, ByVal audioStreamsOnly As Boolean) As List(Of MediaContainers.MediaFile)
            Dim nVideoList As New List(Of MediaContainers.MediaFile)

            'yt-dlp search first, the YouTube results page as fallback
            Dim lstVideoIds As List(Of String) = YtDlp.Search(searchString, 15)
            If lstVideoIds.Count = 0 Then lstVideoIds = SearchVideoIdsOnResultsPage(searchString)
            If lstVideoIds.Count = 0 Then Return nVideoList

            Dim nVideoDict As New SortedDictionary(Of Long, MediaContainers.MediaFile)
            Dim parallelOptions = New ParallelOptions With {
                .MaxDegreeOfParallelism = 8
            }
            Dim nVideoDictLock As New Object
            Parallel.ForEach(lstVideoIds, parallelOptions,
                             Sub(tId As String, loopstate As ParallelLoopState, index As Long)
                                 Dim nVideoDetails = GetVideoDetails(tId)
                                 If nVideoDetails IsNot Nothing Then
                                     SyncLock nVideoDictLock
                                         nVideoDict.Add(index, nVideoDetails)
                                     End SyncLock
                                 End If
                             End Sub)
            nVideoList = nVideoDict.Values.ToList()
            For Each tVideo In nVideoList
                tVideo.Streams.BuildStreamVariants(audioStreamsOnly)
                tVideo.Scraper = "Search"
            Next

            Return nVideoList
        End Function

        Private Shared Function SearchVideoIdsOnResultsPage(ByVal searchString As String) As List(Of String)
            Dim lstVideoIds As New List(Of String)
            Try
                Dim tHTTP As New HTTP
                '&sp=EgIQAQ%253D%253D sets the filter to "video" only (no playlists, channels etc.)
                Dim nHtml As String = tHTTP.DownloadData(String.Concat("https://www.youtube.com/results?search_query=", HttpUtility.UrlEncode(searchString), "&sp=EgIQAQ%253D%253D"))
                If String.IsNullOrEmpty(nHtml) OrElse nHtml.ToLower.Contains("page not found") Then Return lstVideoIds

                Dim regSearchResultsArea As MatchCollection = Regex.Matches(nHtml, "{""responseContext"":{.*?};", RegexOptions.Singleline, TimeSpan.FromSeconds(1))
                If regSearchResultsArea.Count = 1 Then
                    Dim regSearchResults As MatchCollection = Regex.Matches(regSearchResultsArea.Item(0).Value, "{""videoId"":""(.*?)""", RegexOptions.Singleline, TimeSpan.FromSeconds(1))
                    For ctr = 0 To regSearchResults.Count - 1
                        Dim tId As String = regSearchResults.Item(ctr).Groups(1).Value
                        'prevent duplicate entries
                        If Not lstVideoIds.Contains(tId) Then lstVideoIds.Add(tId)
                    Next
                End If
            Catch ex As Exception
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try
            Return lstVideoIds
        End Function

        Private Shared Function SetInformationByITag(ByVal streamList As IEnumerable(Of YtFormat)) As MediaContainers.MediaFile.StreamCollection
            Dim nStreams As New MediaContainers.MediaFile.StreamCollection
            For Each tStream In streamList
                Dim audioStream As MediaContainers.MediaFile.AudioStream = Nothing
                Dim videoStream As MediaContainers.MediaFile.VideoStream = Nothing

                Select Case tStream.Itag
                    Case 5 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 6 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 13 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ144p15fps
                        }
                    Case 17 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 18 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 22 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 34 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 35 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 36 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 37 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 38 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 43 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 44 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 45 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 46 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 82 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 83 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 84 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 85 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 100 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 101 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 102 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 133 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 134 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 135 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 136 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 137 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 139 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q48kbps
                        }
                    Case 140 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 141 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 160 'DASH (video only, 15 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ144p15fps
                        }
                    Case 167 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 168 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 171 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 172 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis,
                            .Bitrate = Enums.AudioBitrate.Q192kbps
                        }
                    Case 218 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 219 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 242 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 243 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 244 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 245 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 246 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 247 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 248 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 249 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q48kbps
                        }
                    Case 250 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q64kbps
                        }
                    Case 251 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 256 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q192kbps
                        }
                    Case 258 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 264 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 266 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 271 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 272 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 278 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 298 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p60fps
                        }
                    Case 299 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p60fps
                        }
                    Case 302 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD720p60fps
                        }
                    Case 303 'DASH (video only, 60 FPSfps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p60fps
                        }
                    Case 308 'DASH (video only, 60 FPSfps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 313 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 325 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.DTSE_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 327 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 328 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.EC3_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 380 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AC3_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 339 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 394 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 395 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 396 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 397 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 398 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 399 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 400 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 401 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case Else
                        _Logger.Warn(String.Format("Unknown YouTube ITAG: {0}, URL: {1}", tStream.Itag, tStream.Uri))
                End Select

                If videoStream IsNot Nothing Then
                    videoStream.FileExtension = tStream.FileExtension
                    videoStream.StreamUrl = tStream.Uri
                    nStreams.VideoStreams.Add(videoStream)
                    If tStream.IsAdaptive Then
                        videoStream.IsAdaptive = True
                    Else
                        videoStream.AudioBitrate = ConvertAudioBitrate(tStream.AudioBitrate)
                        videoStream.AudioCodec = tStream.AudioCodec
                    End If
                ElseIf audioStream IsNot Nothing Then
                    audioStream.FileExtension = tStream.FileExtension
                    audioStream.StreamUrl = tStream.Uri
                    nStreams.AudioStreams.Add(audioStream)
                End If
            Next
            nStreams.AudioStreams.Sort()
            nStreams.VideoStreams.Sort()
            Return nStreams
        End Function

#End Region 'Methods

        '#Region "Nested Types"

        '        Public Class VideoInfo

        '#Region "Properties"

        '            Public Property playabilityStatus As New PlayabilityStatusItem
        '            Public Property streamingData As New StreamingDataItem
        '            Public Property videoDetails As New VideoDetailsItem

        '#End Region 'Properties

        '#Region "Nested Types"

        '            Public Class PlayabilityStatusItem
        '                Public Property status As String
        '                Public Property playableInEmbed As Boolean
        '                Public Property contextParams As String
        '            End Class

        '            Public Class Format
        '                Public Property itag As Integer
        '                Public Property url As String
        '                Public Property mimeType As String
        '                Public Property bitrate As Integer
        '                Public Property width As Integer
        '                Public Property height As Integer
        '                Public Property lastModified As String
        '                Public Property contentLength As String
        '                Public Property quality As String
        '                Public Property qualityLabel As String
        '                Public Property projectionType As String
        '                Public Property averageBitrate As Integer
        '                Public Property audioQuality As String
        '                Public Property approxDurationMs As String
        '                Public Property audioSampleRate As String
        '                Public Property audioChannels As Integer
        '                Public Property signatureCipher As String
        '            End Class

        '            Public Class Range
        '                Public Property start As String
        '                Public Property [end] As String
        '            End Class

        '            Public Class ColorInfo
        '                Public Property primaries As String
        '                Public Property transferCharacteristics As String
        '                Public Property matrixCoefficients As String
        '            End Class

        '            Public Class AdaptiveFormat
        '                Inherits Format
        '                Public Property initRange As New Range
        '                Public Property indexRange As New Range
        '                Public Property fps As Integer
        '                Public Property colorInfo As New ColorInfo
        '                Public Property highReplication As Boolean?
        '            End Class

        '            Public Class StreamingDataItem
        '                Public Property expiresInSeconds As String
        '                Public Property formats As Format()
        '                Public ReadOnly Property HasStreams As Boolean
        '                    Get
        '                        Return formats IsNot Nothing AndAlso formats.Count > 0 OrElse adaptiveFormats IsNot Nothing AndAlso adaptiveFormats.Count > 0
        '                    End Get
        '                End Property
        '                Public Property adaptiveFormats As AdaptiveFormat()
        '            End Class

        '            Public Class VideoDetailsItem
        '                Public Property videoId As String
        '                Public Property title As String
        '                Public Property lengthSeconds As String
        '                Public Property keywords As String()
        '                Public Property channelId As String
        '                Public Property isOwnerViewing As Boolean
        '                Public Property shortDescription As String
        '                Public Property isCrawlable As Boolean
        '                Public Property averageRating As Double
        '                Public Property allowRatings As Boolean
        '                Public Property viewCount As String
        '                Public Property author As String
        '                Public Property isPrivate As Boolean
        '                Public Property isUnpluggedCorpus As Boolean
        '                Public Property isLiveContent As Boolean
        '            End Class

        '#End Region 'Nested Types

        '        End Class

        '#End Region 'Nested Types

    End Class

    ''' <summary>
    ''' One format entry as reported by yt-dlp (format_id is the YouTube itag)
    ''' </summary>
    Public Class YtFormat
        Public Property AudioBitrate As Integer = 0
        Public Property AudioCodec As Enums.AudioCodec = Enums.AudioCodec.UNKNOWN
        Public Property FileExtension As String = String.Empty
        Public Property FormatId As String = String.Empty
        Public Property IsAdaptive As Boolean = False
        Public Property Itag As Integer = 0
        Public Property Uri As String = String.Empty
    End Class
    ''' <summary>
    ''' Wrapper around yt-dlp (https://github.com/yt-dlp/yt-dlp), which is shipped in Ember's Bin folder
    ''' and used to read YouTube video formats and to download trailers and themes.
    ''' </summary>
    Public Class YtDlp

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Public Const FormatParameter As String = "ytdlp_format="
        Public Const DownloadPageURL As String = "https://github.com/yt-dlp/yt-dlp/releases/latest"

        Private Shared ReadOnly _Lock As New Object
        Private Shared _UpdateChecked As Boolean = False
        Private Shared _MissingWarned As Boolean = False

#End Region 'Fields

#Region "Properties"

        Public Shared ReadOnly Property ExePath As String
            Get
                If Master.isWindows Then
                    Return Path.Combine(Functions.AppPath, "Bin", "yt-dlp.exe")
                Else
                    Return "yt-dlp"
                End If
            End Get
        End Property

        Public Shared ReadOnly Property IsAvailable As Boolean
            Get
                Return Not Master.isWindows OrElse File.Exists(ExePath)
            End Get
        End Property

        Public Shared ReadOnly Property MissingHelpText As String
            Get
                Return String.Concat(
                    "Trailer and theme downloads from YouTube need yt-dlp, which is missing from Ember's Bin folder.", Environment.NewLine, Environment.NewLine,
                    "1. Open ", DownloadPageURL, Environment.NewLine,
                    "2. Under ""Assets"", download yt-dlp.exe", Environment.NewLine,
                    "3. Put it in this folder: ", Path.Combine(Functions.AppPath, "Bin"), Environment.NewLine,
                    "4. Try the download again (no restart needed).")
            End Get
        End Property

#End Region 'Properties

#Region "Methods"

        Public Shared Function BuildStreamUrl(ByVal videoId As String, ByVal formatId As String) As String
            Return String.Concat("https://www.youtube.com/watch?v=", videoId, "&", FormatParameter, formatId)
        End Function

        Public Shared Function IsStreamUrl(ByVal url As String) As Boolean
            Return Not String.IsNullOrEmpty(url) AndAlso url.Contains(String.Concat("&", FormatParameter))
        End Function
        ''' <summary>
        ''' Splits a URL created by BuildStreamUrl into the YouTube watch URL and the yt-dlp format id
        ''' </summary>
        Public Shared Function SplitStreamUrl(ByVal url As String, ByRef watchUrl As String, ByRef formatId As String) As Boolean
            If Not IsStreamUrl(url) Then Return False
            Dim iPos As Integer = url.IndexOf(String.Concat("&", FormatParameter))
            watchUrl = url.Substring(0, iPos)
            formatId = url.Substring(iPos + FormatParameter.Length + 1)
            Return True
        End Function
        ''' <summary>
        ''' Returns True if yt-dlp can be used. Shows the "how to get yt-dlp" message once per session if it is missing,
        ''' and lets yt-dlp update itself once per session (YouTube changes often and old versions stop working).
        ''' </summary>
        Public Shared Function EnsureReady() As Boolean
            SyncLock _Lock
                If Not IsAvailable Then
                    _Logger.Warn(String.Concat("[yt-dlp] not found: ", ExePath))
                    If Not _MissingWarned Then
                        _MissingWarned = True
                        Try
                            System.Windows.Forms.MessageBox.Show(MissingHelpText, "Ember Media Manager - yt-dlp needed", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information)
                        Catch ex As Exception
                            _Logger.Error(ex, New StackFrame().GetMethod().Name)
                        End Try
                    End If
                    Return False
                End If
                If Not _UpdateChecked Then
                    _UpdateChecked = True
                    Dim strOut As String = String.Empty
                    Dim strErr As String = String.Empty
                    Dim iExit As Integer = Run("-U", 120000, strOut, strErr)
                    _Logger.Info(String.Format("[yt-dlp] update check (exit {0}): {1} {2}", iExit, strOut.Trim, strErr.Trim))
                End If
                Return True
            End SyncLock
        End Function
        ''' <summary>
        ''' Reads all information of a YouTube video (title, duration, formats)
        ''' </summary>
        Public Shared Function GetInfo(ByVal videoId As String) As JObject
            If String.IsNullOrEmpty(videoId) OrElse Not EnsureReady() Then Return Nothing
            Dim strOut As String = String.Empty
            Dim strErr As String = String.Empty
            Dim iExit As Integer = Run(String.Format("-J --no-playlist --no-warnings --skip-download ""https://www.youtube.com/watch?v={0}""", videoId), 90000, strOut, strErr)
            If iExit = 0 AndAlso Not String.IsNullOrEmpty(strOut) Then
                Try
                    Return JObject.Parse(strOut)
                Catch ex As Exception
                    _Logger.Error(ex, String.Concat("[yt-dlp] could not parse info for ", videoId))
                End Try
            Else
                _Logger.Warn(String.Format("[yt-dlp] no info for {0} (exit {1}): {2}", videoId, iExit, strErr.Trim))
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Downloads a video/audio with the given yt-dlp format selection (e.g. "137+140", "18", "bestaudio")
        ''' into an empty folder and returns the path of the downloaded file
        ''' </summary>
        Public Shared Function Download(ByVal url As String, ByVal formatSelection As String, ByVal outputFolder As String) As String
            If String.IsNullOrEmpty(url) OrElse Not EnsureReady() Then Return String.Empty
            Try
                If Directory.Exists(outputFolder) Then Directory.Delete(outputFolder, True)
                Directory.CreateDirectory(outputFolder)
                Dim strArgs As String = String.Format("--no-playlist --no-warnings --no-part --no-mtime -f ""{0}"" --merge-output-format mkv -o ""{1}""",
                                                      formatSelection, Path.Combine(outputFolder, "output.%(ext)s"))
                If Master.isWindows Then strArgs = String.Format("{0} --ffmpeg-location ""{1}""", strArgs, Functions.GetFFMpeg)
                strArgs = String.Format("{0} ""{1}""", strArgs, url)
                Dim strOut As String = String.Empty
                Dim strErr As String = String.Empty
                Dim iExit As Integer = Run(strArgs, 900000, strOut, strErr)
                Dim strFile As String = Directory.GetFiles(outputFolder, "output.*").FirstOrDefault(Function(f) Not f.EndsWith(".part") AndAlso Not f.EndsWith(".ytdl"))
                If iExit = 0 AndAlso Not String.IsNullOrEmpty(strFile) Then
                    Return strFile
                End If
                _Logger.Warn(String.Format("[yt-dlp] download failed for {0} [{1}] (exit {2}): {3}", url, formatSelection, iExit, strErr.Trim))
            Catch ex As Exception
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try
            Return String.Empty
        End Function

        ''' <summary>
        ''' Searches YouTube and returns the video ids of the first results
        ''' </summary>
        Public Shared Function Search(ByVal searchString As String, ByVal maxResults As Integer) As List(Of String)
            Dim lstIds As New List(Of String)
            If String.IsNullOrEmpty(searchString) OrElse Not EnsureReady() Then Return lstIds
            Dim strOut As String = String.Empty
            Dim strErr As String = String.Empty
            Dim strQuery As String = searchString.Replace("""", " ")
            Dim iExit As Integer = Run(String.Format("-J --flat-playlist --no-warnings ""ytsearch{0}:{1}""", maxResults, strQuery), 60000, strOut, strErr)
            If iExit = 0 AndAlso Not String.IsNullOrEmpty(strOut) Then
                Try
                    Dim jEntries = TryCast(JObject.Parse(strOut)("entries"), JArray)
                    If jEntries IsNot Nothing Then
                        For Each jEntry As JToken In jEntries
                            Dim strId As String = jEntry.Value(Of String)("id")
                            If Not String.IsNullOrEmpty(strId) AndAlso Not lstIds.Contains(strId) Then lstIds.Add(strId)
                        Next
                    End If
                Catch ex As Exception
                    _Logger.Error(ex, "[yt-dlp] could not parse search result")
                End Try
            Else
                _Logger.Warn(String.Format("[yt-dlp] search failed (exit {0}): {1}", iExit, strErr.Trim))
            End If
            Return lstIds
        End Function

        Private Shared Function Run(ByVal arguments As String, ByVal timeoutMs As Integer, ByRef stdOut As String, ByRef stdErr As String) As Integer
            Try
                Using pYtDlp As New Process()
                    pYtDlp.StartInfo.FileName = ExePath
                    'ignore any personal yt-dlp config (e.g. --write-thumbnail) so Ember gets exactly what it asked for
                    pYtDlp.StartInfo.Arguments = String.Concat("--ignore-config ", arguments)
                    pYtDlp.StartInfo.UseShellExecute = False
                    pYtDlp.StartInfo.CreateNoWindow = True
                    pYtDlp.StartInfo.RedirectStandardOutput = True
                    pYtDlp.StartInfo.RedirectStandardError = True
                    pYtDlp.StartInfo.StandardOutputEncoding = System.Text.Encoding.UTF8
                    pYtDlp.StartInfo.StandardErrorEncoding = System.Text.Encoding.UTF8
                    pYtDlp.StartInfo.EnvironmentVariables("PYTHONIOENCODING") = "utf-8"
                    pYtDlp.Start()
                    Dim tOut As Task(Of String) = pYtDlp.StandardOutput.ReadToEndAsync()
                    Dim tErr As Task(Of String) = pYtDlp.StandardError.ReadToEndAsync()
                    If Not pYtDlp.WaitForExit(timeoutMs) Then
                        Try
                            pYtDlp.Kill()
                        Catch
                        End Try
                        stdOut = String.Empty
                        stdErr = "timeout"
                        Return -1
                    End If
                    pYtDlp.WaitForExit()
                    stdOut = tOut.Result
                    stdErr = tErr.Result
                    Return pYtDlp.ExitCode
                End Using
            Catch ex As Exception
                _Logger.Error(ex, String.Concat("[yt-dlp] could not start ", ExePath))
                stdOut = String.Empty
                stdErr = ex.Message
                Return -1
            End Try
        End Function

#End Region 'Methods

    End Class

    Public Class UrlUtils

#Region "Fields"

        Private Shared ReadOnly YouTubeUrlRegex As Regex = New Regex("youtu(?:\.be|be\.com)/(?:(.*)v(/|=)|(.*/)?)([a-zA-Z0-9-_]+)", RegexOptions.IgnoreCase)

#End Region 'Fields

#Region "Methods"

        Public Shared Function GetVideoIDFromURL(ByVal url As String, ByRef id As String) As Boolean
            Dim ytMatch As Match = YouTubeUrlRegex.Match(url)
            If ytMatch.Success Then
                id = ytMatch.Groups(4).ToString
                Return True
            Else
                id = String.Empty
                Return False
            End If
        End Function

        Public Shared Function IsYouTubeUrl(ByVal url As String) As Boolean
            Dim result As Match = YouTubeUrlRegex.Match(url)
            Return result.Success
        End Function

#End Region 'Methods

    End Class

End Namespace