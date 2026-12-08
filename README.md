# Zliczanie Reportów – ProjectRPG

Aplikacja dla administracji ProjectRPG (MTA:SA). Liczy w logach MTA linijki
`R> TwójNick przyjął zgłoszenie` / `odrzucił zgłoszenie` i pokazuje wyniki
w tygodniach od piątku 17:30 do następnego piątku 17:30.

Napisana w **C# (.NET 11, WPF)**. Aktualizuje się automatycznie przez **Velopack + GitHub Releases**.

---

## 1. Jednorazowe przygotowanie (u Ciebie)

1. Zainstaluj **.NET 11 SDK**: https://dotnet.microsoft.com/download/dotnet/11.0
2. Zainstaluj **Visual Studio 2022 Community** (zaznacz „Programowanie aplikacji klasycznych .NET”)
   albo **VS Code** z dodatkiem *C# Dev Kit*.
3. Załóż na GitHubie **publiczne** repozytorium, np. `ZliczanieReportow`, i wrzuć do niego cały ten folder.
   - Publiczne, bo aplikacje użytkowników pobierają aktualizacje bez logowania.
4. Uruchom podgląd: otwórz `src/ZliczanieReportow/ZliczanieReportow.csproj` i naciśnij **F5**
   (albo w terminalu: `dotnet run --project src/ZliczanieReportow`).
   W tym trybie aktualizacje są wyłączone – działają tylko w wersji zainstalowanej.

## 2. Wydanie nowej wersji (za każdym razem)

1. Zmień kod.
2. Wpisz w `CHANGELOG.md`, co się zmieniło (to zobaczą użytkownicy w pasku aktualizacji).
3. W terminalu w folderze projektu:

   ```
   git add .
   git commit -m "Opis zmian"
   git push
   git tag v2.0.1
   git push origin v2.0.1
   ```

4. Gotowe. GitHub Actions (zakładka **Actions** w repo) w ok. 3–5 minut:
   - zbuduje aplikację,
   - zrobi instalator `ZliczanieReportow-win-Setup.exe`,
   - opublikuje wydanie w zakładce **Releases**.

Wszyscy, którzy mają aplikację, w ciągu 2 godzin (lub od razu po uruchomieniu)
zobaczą pomarańczowy pasek **„Dostępna nowa wersja”** i przycisk **„Aktualizuj teraz”**.
Kliknięcie pobiera aktualizację i restartuje aplikację – nic nie trzeba ściągać ręcznie.

> Numer wersji bierze się z taga (`v2.0.1` → `2.0.1`). Każdy kolejny tag musi być wyższy.

## 3. Co dać użytkownikom

Tylko raz: link do pliku **`ZliczanieReportow-win-Setup.exe`** z zakładki Releases.
Instalator nie wymaga uprawnień administratora, tworzy skrót na pulpicie i w menu Start.
Dalej wszystko aktualizuje się samo.

Przy pierwszym uruchomieniu Windows SmartScreen może pokazać „System Windows ochronił komputer”
→ **Więcej informacji → Uruchom mimo to**. To normalne dla aplikacji bez płatnego certyfikatu.

## 4. Przejście ze starej wersji (Python)

Nowa aplikacja używa tej samej bazy `%APPDATA%\ZliczanieReportow\zliczanie.db`,
więc nick, folder logów i cała historia reportów przenoszą się same.
Przy pierwszym uruchomieniu zatrzymuje stary watcher i usuwa stary `.bat` z Autostartu
(jeśli był włączony, włącza autostart w nowej wersji).
Starą aplikację `.exe` można potem po prostu usunąć.

## Struktura

```
src/ZliczanieReportow/
  Program.cs              start aplikacji (Velopack + jedna kopia naraz)
  MainWindow.xaml(.cs)    wygląd i logika okna
  App.xaml                kolory i style (motyw ProjectRPG)
  Services/
    LogScanner.cs         czytanie logów MTA (tylko nowe linijki)
    Database.cs           baza SQLite w AppData
    WeekStats.cs          liczenie tygodni pt 17:30 → pt 17:30
    Updater.cs            aktualizacje z GitHub Releases
    Autostart.cs          autostart przez rejestr Windows
.github/workflows/release.yml   automatyczne wydania po wypchnięciu taga
```
