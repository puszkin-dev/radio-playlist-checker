# Radio Playlist Checker

Lekka aplikacja na Windows do przeglądania historii emisji polskich i zagranicznych stacji radiowych. Autor — Grzegorz Przystupa.

## Uruchomienie

Pobierz plik EXE z sekcji [Releases](https://github.com/puszkin-dev/radio-playlist-checker/releases) i uruchom go. Aplikacja korzysta z .NET Framework oraz z połączenia z internetem.

Wybierz źródło, stację, datę i godzinę lub pierwszą pozycję **Cały dzień**. W zakładce odSluchane.eu wpisz fragment nazwy w polu **Szukaj stacji po nazwie**, aby zawęzić listę stacji. Po pobraniu playlisty strzałka w dół zaznacza kolejno godzinę emisji i utwór. Na wierszu utworu użyj **Shift+F10 → Kopiuj**, aby skopiować wykonawcę i tytuł. Na wierszu utworu pierwsza strzałka w prawo przechodzi do **Odsłuchaj w YouTube**, a druga do **Odsłuchaj w Spotify**. **Enter** otwiera wybrany serwis w przeglądarce, a **Esc** wraca do playlisty. W zakładce **Ustawienia** możesz włączyć próbę otwarcia bezpośredniego linku YouTube. Gdy link jest niedostępny, aplikacja otwiera wyniki wyszukiwania. Preferencja jest zapisywana w pliku settings.ini obok programu. Po pobraniu playlisty użyj przycisku **Zapisz playlistę do pliku (Ctrl+S)** lub skrótu **Ctrl+S**, aby zapisać cały wyświetlony zakres do TXT, CSV albo JSON. Proponowana nazwa pliku zawiera stację i datę, a przy zapisie pojedynczej godziny także godzinę rozpoczęcia. W razie błędu można ponowić pobieranie albo zapisać log.

W zakładce **Wyszukiwarka utworów (Odsluchane.eu)** możesz wyszukać historię emisji utworu. Wpisz tytuł lub wykonawcę i wybierz **Szukaj utworu**. **Enter** na wybranym wyniku otwiera historię emisji w aplikacji. Po liście dat, godzin i stacji poruszaj się strzałkami. Z ostatniego wpisu **↓** przechodzi do przycisku **Więcej emisji**. **Enter** pobiera kolejną stronę, a **↑** wraca do ostatniego wpisu. Kolejne **↓** przechodzi do **Wróć do wyników** i tam się zatrzymuje. **Enter** na tym przycisku lub **Esc** wraca do wybranego wyniku. Przycisk **Więcej wyników** pobiera kolejną stronę wyszukiwania.

W zakładce Online Radio Box najpierw znajduje się wyszukiwarka stacji, a pod nią listy kraju i stacji. Aplikacja dopisuje kolejne stacje w tle i pozwala korzystać z już pobranych pozycji. Dostępność playlist zależy od stacji.

Źródła danych to [odSluchane.eu](https://www.odsluchane.eu/) oraz [Online Radio Box](https://onlineradiobox.com/). Dostępność historii zależy od serwisu i stacji.

## Skróty klawiaturowe

- **Alt+F** przenosi fokus do pola wyszukiwania w bieżącej zakładce.
- **Alt+W** uruchamia wyszukiwanie w zakładce utworów lub pobiera playlistę w zakładce stacji.

Na liście dat w **odSluchane.eu**:

- **↑ / ↓** przechodzą o jeden dzień.
- **← / →** przechodzą o miesiąc, a **Alt+← / Alt+→** o rok.
- **Page Up / Page Down** przechodzą o 14 dni.
- **Home** wybiera 1 stycznia 2008 r., a **End** bieżącą datę.

Gdy docelowy miesiąc jest krótszy, aplikacja wybiera jego ostatni dzień.

## Kompilacja

W katalogu repozytorium uruchom polecenie w PowerShell.

```powershell
& "$env:WINDIR/Microsoft.NET/Framework/v4.0.30319/csc.exe" /nologo /target:winexe '/out:Radio Playlist Checker.exe' /resource:Stacje.json,Stacje.json '/resource:Stacje Online Radio Box.json,BoxStations.json' '/resource:Kraje Online Radio Box.json,BoxCountries.json' /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll 'Radio Playlist Checker.cs'
```
