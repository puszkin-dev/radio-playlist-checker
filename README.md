# Radio Playlist Checker

Lekka aplikacja na Windows do przeglądania historii emisji polskich i zagranicznych stacji radiowych. Autor — Grzegorz Przystupa.

## Uruchomienie

Pobierz plik EXE z sekcji [Releases](https://github.com/puszkin-dev/radio-playlist-checker/releases) i uruchom go. Aplikacja korzysta z .NET Framework oraz z połączenia z internetem.

Wybierz źródło, stację, datę i godzinę. W zakładce odSluchane.eu wpisz fragment nazwy w polu **Szukaj stacji po nazwie**, aby zawęzić listę stacji. Po pobraniu playlisty strzałka w dół zaznacza kolejno godzinę emisji i utwór. Na wierszu utworu użyj **Shift+F10 → Kopiuj**, aby skopiować wykonawcę i tytuł. W razie błędu można ponowić pobieranie albo zapisać log.

W zakładce Online Radio Box przycisk **Katalog krajów** pozwala przeglądać stacje według kraju i strony katalogu. Wybrana stacja pojawi się na głównej liście aplikacji. Dostępność playlist zależy od stacji.

Źródła danych to [odSluchane.eu](https://www.odsluchane.eu/) oraz [Online Radio Box](https://onlineradiobox.com/). Dostępność historii zależy od serwisu i stacji.

## Kompilacja

W katalogu repozytorium uruchom polecenie w PowerShell.

```powershell
& "$env:WINDIR/Microsoft.NET/Framework/v4.0.30319/csc.exe" /nologo /target:winexe '/out:Radio Playlist Checker.exe' /resource:Stacje.json,Stacje.json '/resource:Stacje Online Radio Box.json,BoxStations.json' '/resource:Kraje Online Radio Box.json,BoxCountries.json' /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll 'Radio Playlist Checker.cs'
```
