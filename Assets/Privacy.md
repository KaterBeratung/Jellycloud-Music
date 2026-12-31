Applies to the app “Jellycloud Music” on Windows  
As of: 31 December 2026

There is no analytics, no advertising and no tracking. The app connects to the server you enter yourself: Downtify or a Subsonic server such as Navidrome. The developer runs no server for the app and stores no data about you. In addition, the app looks for updates on GitHub, fetches pictures and some search results from other providers and asks Deezer for individual mixes. It shows what you are listening to on Discord only if you switch that on. What this means in detail is described below.

## Controller

Alexander Schulze  
Am Tyrol 3  
58675 Hemer  
E-mail: info@jellycloud.de

## On your device

The app stores data in your Windows user account, mainly in the folder %LOCALAPPDATA%\JellycloudMusic. None of it goes to the developer.

The app encrypts the data files whose names end in .json or .dat with Windows data protection (DPAPI) and binds them to your Windows user account. They cannot be read under another account. Programs running under your own account could, however, decrypt them as well. Files from earlier versions that are still in plain text are encrypted by the app on first start. Music files remain unencrypted.

- Sign-in, only with “Stay signed in”: server address, server ID, username, the access key of this device and, after signing in with a password, the web session for management together with your role. The file session.dat is encrypted for your user account with Windows data protection (DPAPI). Your password is not stored. With a Subsonic server it holds, instead of the access key, a check value made from your password and a random number, together with that random number. The app sends both with every request to that server; it neither sends nor stores the password itself.
- Library for a quick start, only with “Stay signed in”: the file library.json contains songs, playlists, favorites, podcasts, music videos, the features of the server, server address and username. It is encrypted and contains no access key.
- Mixes, only with “Stay signed in”: the file mixes.json contains the last compiled songs of “Mixed for you” including “Most played”, your radios and your genre mixes, the last 60 songs you listened to, the ID of your server and your username. It is encrypted and contains no access key.
- Favorites marked in advance, only with “Stay signed in”: if you click the heart on a song that is not yet on the server, the app notes it in the file wishes.json: the details of the song, the time, the ID of your server and your username. It is encrypted and contains no access key. The note is dropped as soon as the song has been made a favorite and expires after seven days.
- List of played and suggested songs, only with “Stay signed in”: the file played.json contains title and first artist of the last 2000 songs you played or were given as a suggestion by smart shuffle or “Keep playing endlessly”, in simplified spelling, plus the ID of your server and your username. With it the app tries to suggest new things. It is encrypted and contains no access key.
- Playback list history, only with “Stay signed in”: the file history.json contains the IDs of up to 100 recently played songs of your library, plus the ID of your server and your username. It is encrypted and contains no access key. “Remove” next to the history empties it except for the current song.
- Recently played: the subfolder Recent holds, per server and user, the last 60 played songs of your library with ID, title, artist and album, so that the list is still there after a restart or update. The file is encrypted and its name reveals nothing about the account. It is created even without “Stay signed in” and is kept when you sign out. In the settings, “Clear Recently Played” deletes the list of the signed-in account together with its file. The played songs kept for the mixes in the file mixes.json are not affected.
- Search history: the subfolder Searches holds, per server and user, the last 8 search terms, also encrypted. It is created even without “Stay signed in” and is kept when you sign out. “Clear History” in search removes it.
- Saved playlists and albums: playlists and albums you keep with “Save” (address, name and cover address) are stored by the app in your account on your server. If that is not possible, for example when signed in with a pairing code, they stay on the device and are deleted when you sign out. The encrypted file saved-links.json with the ID of your server and your username serves this purpose; without “Stay signed in” the app keeps them only until it is closed. If the server accepts them later, the app stores them there and removes them from the device.
- Settings: the encrypted file settings.json contains appearance, the chosen language, volume, window size and position, sorting, lyrics offsets, genres you added yourself, a random ID of this installation, the name you gave this device and, with “Remember last playback”, the last queue together with the name of the playlist or album it comes from, with the ID of your server and your username. This also applies without “Stay signed in”.
- Offline songs: the music files are stored unencrypted in the subfolder Offline, their details encrypted next to them, separated by server and account. Next to each copy, also unencrypted, lies its cover. If the cover changes on the server, the app fetches it again. If you keep a playlist up to date offline, the file behalten.dat in this folder remembers, encrypted, its name and the IDs of the songs whose copy you removed yourself.
- Cache for played songs, 1 GB by default: songs of your library and from online that you have played are stored by the app as files in the subfolder Cache, separated by server and account, so that they start immediately next time. The files are unencrypted and their names reveal nothing about their content. When the limit is reached, whatever has not been played for the longest time goes first. Under “Settings”, “Cache” you change the limit, clear it or switch it off with “Off”. It is emptied when you sign out, without “Stay signed in” also when you close the app and, if it was not closed properly, at the next start.
- Covers and artist photos: covers and artist photos are cached on the device (at most 250 MB) and deleted when you sign out. They are stored unencrypted in the subfolder Covers and their file names reveal nothing about their content. The app shows them from there immediately and fetches a picture older than one day again afterwards. When the limit is reached, the oldest go first. The cache is also emptied after a playlist cover has been changed, without “Stay signed in” additionally when you close the app and, if it was not closed properly, at the next start.
- Loudness readings, only with “Stay signed in”: for songs that you have played with “Volume leveling”, had next in the queue or saved on this PC, the file loudness.json contains the ID of the song on the server and two readings, plus the ID of your server and your username. It is encrypted and contains no access key.
- Log: the component for installation and updates (Velopack) writes a log of program start, installation and updates under %LOCALAPPDATA%\velopack. It contains version numbers, times and file paths and therefore also your Windows username. The app does not send it anywhere.
- Crash log: the file protokoll.log records how far a start got and what the app failed on: time, versions of app and Windows, screen size and scaling, error messages with program locations. The app replaces server addresses, usernames and keys in it as far as it recognizes them. The file is unencrypted, stays small and is not sent anywhere.
- Safety net: the file start.marke records whether the last start succeeded. If it crashed, the app moves the state derived from your server (such as library.json and mixes.json) into the subfolder beiseite and adds a copy of the settings. This subfolder is deleted when you sign out.
- Files you save yourself (such as downloads, ZIP archives or backups) are stored where you put them. When sharing, the app copies text to the clipboard.

During playback, Windows shows title, artist and cover in its media controls. Windows may cache pictures from the internet.

When you sign out, the app removes the stored sign-in, the stored library, the mixes, favorites marked in advance, the list of played and suggested songs, the playback list history, the remembered queue, the loudness readings, the playlists and albums saved on the device, the cache, the covers and artist photos and the subfolder beiseite. Settings, offline songs, “Recently played”, the search history, logs and files you saved yourself remain. You remove offline songs before signing out under “Settings” in the “Offline storage” section. The device stays registered in Downtify until you revoke it there. Uninstalling also leaves the folders %LOCALAPPDATA%\JellycloudMusic and %LOCALAPPDATA%\velopack in place. If you want to remove everything, delete them yourself.

## Your server

Sign-in, library, playback, downloads, management and whatever you upload yourself (such as pictures, audio files, backups or a cookies.txt) go through your server, as do search terms and pasted links. In search the terms go to it while you type: after a short pause, from two characters on, for results outside your library. So that songs from online start faster, the app has the server fetch the most likely next ones in advance: up to three songs of a search or an opened online list and the next two of playback. When you sign in, username and password or the pairing code go to it. The app tells it the name of this device, the platform (Windows) and the random ID of this installation. The default name is “Windows · ” followed by the name of your computer; you can change it under “Devices” in the player bar. If the device is still called “Jellycloud Music” on the server, the app renames it as soon as you are signed in with a password. For recommendations and mixes it sends the server details from your library, such as artists, albums, favorites and playlist names. For “Mixed for you” it also asks it in the background for songs similar to one song each of your most played artists, and for “Radios for you” once a day about up to ten songs that stand for your taste. For the covers of mixes and radios it gives it artist names and receives their photos, which the server fetches from Deezer. After signing in with a password it additionally reads your listening statistics from it once a day for “Most played”. If smart shuffle is on, it asks it for songs similar to up to four songs of the current list. With “Keep playing endlessly”, on by default, it asks it for songs similar to the current song and to up to three further songs of the list. With “Volume leveling” and when saving a song on this PC it asks it for the song's loudness readings. If you are signed in as an administrator with a password and a reading is missing, it starts measuring the library at most once a day. The server loads the “Top 100” and the songs of a genre mix from Deezer for the app. The app also stores your favorites and playlists there and, for podcasts, the listening position. What is stored there and for how long is determined by the operator of the server. They can also pass data on to further services, for example to ListenBrainz if that is set up.

With “Don't suggest anymore” your server stores the name of the artist in your account. “Save on the server” for lyrics changes the time stamps in the file on the server, for all users. If you change an artist photo as an administrator, your server asks other providers for suggestions using the artist name; adopted and own pictures are then stored on the server.

- Live activity and remote control, on by default: while you listen or pause, the app reports title, artist, album, duration, position, volume, the queue (songs of your library and streamed songs, for the latter also the cover address) and the name of this device. Your other devices with the same account see this under “Devices” and can control or take over playback, as can your server. Even when nothing is playing, the open app reports that this device can be reached, so that you can select it on your other devices. Whoever administers the server can see what is playing. You can switch this off under “Settings”, “Downtify”, “Live activity and remote control”. If you control another device yourself or hand playback to it, the commands and, when switching or when you start something here for that device, the queue still go through your server.
- Played songs, on by default: once you have listened to a song of your library halfway or for four minutes, the app reports the song and the time for history and statistics. You can switch this off in the same place under “Report played songs”.

As long as you are signed in, the app also keeps a connection to the server open over which the server reports changes to the library, even with live activity switched off.

With a Subsonic server the app reports only what Subsonic provides for: requests for library, playback and playlists, favorites and played songs. Online content, preloading, radios and remote control do not exist there, and the app keeps no connection to the server open. What is said above about Downtify does not apply to it.

If the address of your server begins with http://, data is transmitted unencrypted, including password and access key.

## Updates via GitHub

The installed or portable app looks for a new version in the releases on GitHub shortly after starting and then every six hours, even without sign-in. For this it connects to api.github.com, github.com and the download servers under githubusercontent.com (GitHub, Inc., USA). An update is downloaded and installed only once you agree. If the last start crashed, the installed app asks whether there is an update even before opening, if the automatic check is on. In doing so GitHub sees your IP address, the time, which project is queried and that Velopack is asking with its version number. No details about you, your server or your library are sent.

The automatic check is on by default. You switch it off under “Settings”, “App and account”, “Check for updates automatically”. The manual check (“Check for updates”) only asks when you click it.

## Discord status

The switch “Show on Discord” under “Settings”, “Playback” is off by default. If you switch it on and Discord is running on your computer, the app passes the following to the Discord program during playback: title, artist, album, start and end of the current song, a picture, the ID of the app at Discord and the process number of the app. For podcasts these are details of the episode and the show. For files without details, the title may be the file name. Discord, a provider from the USA, shows these details on your profile to others as well, depending on your settings in Discord.

The picture sent is the public address of the cover at Spotify, YouTube, Deezer or Apple, otherwise the address of the app icon at Discord. The picture for Discord is retrieved from there. Addresses of your server, access keys and private links are not sent to Discord.

If a song has no public cover address, the app asks Deezer (api.deezer.com) for one; artist and title are sent there, without an account and without details of your server. This happens only while the switch is on and not for radio, podcasts and videos.

Pause, stop, signing out and closing remove the status. The legal basis is your consent (Art. 6(1)(a) GDPR). You withdraw it by switching the switch off. What Discord stores is governed by Discord's privacy policy: https://discord.com/privacy.

## Other providers

- Pictures: for search, Discover, mixes, “Keep playing endlessly”, artist pages, “Watch”, podcasts, music videos and the suggestions when changing an artist photo, your server (Deezer in the case of Release Radar) gives addresses of pictures located at music, video and podcast providers such as Spotify, YouTube or Deezer. The app loads them directly from there. The provider sees your IP address in the process. The same applies to cover addresses that your other devices report for streamed songs.
- Podcast feeds: when you open a show or look at a podcast before subscribing, the app reads its RSS feed directly from the provider, because only the feed lists the covers of the individual episodes. The provider sees your IP address, the name of the app and the address of the feed, which for private feeds includes the access code in it. Nothing about your server or your sign-in is sent.
- Deezer: the app also asks Deezer (api.deezer.com) itself: when you enter something in search (while typing, after a short pause, from two characters on), when you share a song or copy a playlist as a text list with links, for a missing cover in the Discord status, when you open or play a genre mix and once a week on its own for Release Radar. Only the search term, the genre, artist and title or, for Release Radar, the names of up to 18 of your most played artists are sent there, without an account and without details of your server. If your server only allows the own library, search stays on this device and there is neither Release Radar nor genre mixes.
- song.link: shared links lead to song.link. The app itself does not call this service.
- Links: if you click a link, for example to a purchase offer or to this statement on the web, your browser opens it. The statement of the respective site then applies.

The providers named may also process data outside the European Union. Their privacy policies apply.

## Windows and Microsoft components

The app uses Microsoft components (.NET and Windows App SDK). These and Windows itself may send data to Microsoft, such as error reports after a crash, depending on your diagnostic settings. The app itself collects nothing for this. You find the settings in Windows under “Privacy & security”, “Diagnostics & feedback”.

## Purposes and legal bases

If you write an e-mail, your details are processed in order to answer you (Art. 6(1)(b) or (f) GDPR) and deleted once the enquiry is settled and there is no retention obligation.

The check for updates ensures that bugs and security gaps can be fixed (Art. 6(1)(f) GDPR).

What the app exchanges with your server is processed not by the developer but by the operator of that server.

## Your rights

Under the GDPR you have the right of access, rectification, erasure, restriction of processing, data portability and objection, the right to withdraw a consent and the right to lodge a complaint with a data protection supervisory authority. Questions are answered at info@jellycloud.de.
