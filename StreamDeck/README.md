# Stream Deck — Mikrofonator 3000

Wymagana aplikacja Mikrofonator 3000 **1.19+**, Windows 10/11 i Stream Deck 7.1+.
Zainstaluj `dist/pl.ttc.mikrofonator3000.streamDeckPlugin` dwuklikiem. W Stream Deck pojawi się kategoria **Mikrofonator 3000**. Przeciągnij wybrane akcje na przyciski i ustaw ich parametry w dolnym panelu.

* **Mikrofon** — przełączanie albo osobne przyciski Włącz/Wyłącz; stan jest synchronizowany z aplikacją. Dotyczy przetwarzania i wysyłania dźwięku przez Mikrofonator.
* **Wczytaj preset** — Normal usage, Alastor, Czysty, Studio, Telefon, Megafon, Anonim.
* **Filtr** — przełączanie dowolnego z podstawowych filtrów, preverb, reverb, echo, bramki, redukcji szumów lub Anty-echo (dźwięk komputera).
* **Preset pojedynczego filtra** — presety fabryczne i własne zapisane w aplikacji; opcjonalne włączenie filtra przy wczytaniu. Presety Anty-echo wymagają aplikacji 1.20+. Po zapisaniu nowego presetu kliknij „Odśwież presety i połączenie”.
* **Odsłuch** — przełączanie odsłuchu bez zatrzymywania wysyłania głosu.
* **Zmień głośność** — krok od −24 do +24 dB dla wejścia lub wyjścia, z uwzględnieniem zakresu suwaka aplikacji.
* **Pokaż aplikację** — przywołanie działającego okna.

Przyciski pokazują „BRAK APKI”, gdy aplikacja nie działa lub uruchomiono starszą wersję. Wtyczka nie uruchamia drugiej instancji, nie klika w interfejs i nie włącza mikrofonu podczas ładowania profilu. Uruchom aplikację 1.19 ręcznie lub z autostartu. Zielony przycisk oznacza aktywną funkcję; błędne polecenie daje ostrzeżenie Stream Decka. Powrót połączenia jest automatyczny.

## Budowanie i testy

`.NET SDK 10`, Python z Pillow i oficjalny `@elgato/cli`. Uruchom `./build.ps1`. Testy bez urządzeń audio: `dotnet run --project ../Tests/StreamDeckRegression -c Release`.

Wtyczka jest samodzielnym natywnym programem, komunikuje się z Elgato przez udokumentowane WebSocket API, a z aplikacją przez lokalny named pipe dostępny tylko dla bieżącego użytkownika Windows. Nie wymaga Node.js na komputerze użytkownika ani otwierania portu sieciowego dla aplikacji audio.

Dokumentacja Elgato: https://docs.elgato.com/streamdeck/sdk/references/websocket/plugin/
