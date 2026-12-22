# netx

## Moduł Default

`Default` jest wzorcem nowego modułu o spójnej odpowiedzialności, a nie miejscem
na wszystkie nowe funkcje. Host jawnie rejestruje go przez `IModule`; kontrakty
HTTP i wewnętrzne API `IExampleApi` są od siebie niezależne. Dane są zapisywane
w PostgreSQL w schemacie `default`. Każdy moduł może mieć własny schemat i
connection string, również korzystając ze wspólnej bazy.

## Konfiguracja modułów

Host deklaruje moduły w `src/Web/HostModules.cs` przez `ModuleDeclaration.Enabled`
lub `ModuleDeclaration.Disabled`. Można wybrać stan na podstawie
`builder.Environment`; zmiana wymaga ponownego uruchomienia. Moduł usunięty
z projektu nie wymaga deklaracji. Wyłączony moduł pozostaje jawnie wymieniony,
ale nie rejestruje usług ani endpointów.

Każdy `IModule` podaje niepusty identyfikator i wymagane identyfikatory innych
modułów w `RequiredDependencies`. Identyfikatory są porównywane z uwzględnieniem
wielkości liter. `ModuleConfiguration` przed rejestracją usług sprawdza duplikaty,
brakujące lub wyłączone zależności oraz cykle. Usługi są rejestrowane w kolejności
deklaracji, więc w razie potrzeby zależności należy zadeklarować wcześniej.

## Handlery poleceń i zapytań

Każdy konkretny komunikat `IQuery<T>`, `ICommand<T>` lub `ICommand` we włączonym
module musi mieć dokładnie jeden handler. Zarejestruj go w `IModule.RegisterServices`
przez `AddQueryHandler` lub `AddCommandHandler`.

Podczas startu host sprawdza komunikaty z zestawów włączonych modułów i porównuje
je z końcową konfiguracją DI. Brak handlera lub więcej niż jedna rejestracja
zatrzymuje start przed obsługą żądań. Komunikat błędu wskazuje typ komunikatu
i rodzaj problemu. Sprawdzenie nie tworzy handlerów ani ich zależności i nie
wymaga bazy danych. Wyłączone moduły nie rejestrują handlerów i są pomijane
podczas tego sprawdzenia.

## Środowisko lokalne

Wymagane są .NET SDK 10 i Docker Compose. Uruchom bazę i zastosuj migracje
osobnym runnerem (PowerShell):

```powershell
Copy-Item .env.example .env
docker compose up -d postgres
$env:ConnectionStrings__Default = 'Host=localhost;Database=netx;Username=netx;Password=netx-local-only'
dotnet run --project src/Migrations -- Default
docker compose up --build -d web
```

Host jest dostępny pod `http://localhost:8080`. W środowisku Development wyślij
POST do `/default/examples` z JSON `{"name":"Przykład"}`, a następnie GET pod
adres z nagłówka `Location`. Endpointy przykładowe nie są mapowane w innych
środowiskach; wewnętrzne API jest dostępne w każdym środowisku. Dane pozostają
w katalogu `.volumes/postgres` po restarcie hosta.

Alternatywnie, po uruchomieniu bazy i migracji można uruchomić host lokalnie:
`dotnet run --project src/Web --launch-profile http`. Wymaga on ustawionego
wyżej `ConnectionStrings__Default`. Dane dostępowe Compose są przeznaczone
wyłącznie do lokalnego środowiska.

Migracje są osobnym krokiem wdrożenia i nie są wykonywane przy starcie hosta.
Runner wymaga nazwy modułu i zmiennej `ConnectionStrings__Default`. Historia
migracji FluentMigrator znajduje się w `default."Migrations"`.
Ponowne uruchomienie pomija migracje zapisane w historii. Runner stosuje blokadę
PostgreSQL dla modułu i bazy; równoległe uruchomienie tego samego modułu kończy
się błędem. Blokada jest zwalniana po zakończeniu połączenia runnera.
Runner wymaga połączenia bezpośredniego lub pośrednika z poolingiem sesji;
pooling transakcji nie zachowuje blokady sesyjnej przez cały krok.

## Migracje podczas wdrożenia

Wersja, która rozdziela identyfikatory `Example`, wymaga odtworzenia bazy modułu
`Default` wraz z historią migracji. [ADR 0005](docs/adr/0005-public-record-identifiers.md)

CI buduje obraz migracji i udostępnia go jako artefakt `netx-migrations` dla
danego przebiegu. Pobierz i rozpakuj artefakt z tego samego commita co wdrażany
host, a następnie załaduj obraz i uruchom go przed hostem (PowerShell):

```powershell
docker load -i netx-migrations.tar
$env:ConnectionStrings__Default = '<connection string do docelowej bazy>'
docker run --rm -e ConnectionStrings__Default netx-migrations:<commit-sha> Default
if ($LASTEXITCODE -ne 0) { throw 'Migracja Default nie powiodła się' }
```

Przekaż sekret z bezpiecznej konfiguracji środowiska, nie zapisuj go w repozytorium.
Adres bazy musi być osiągalny z kontenera; `localhost` oznacza kontener, nie hosta.
Uruchamiaj moduły kolejno, po jednym kontenerze dla każdego, i wdróż host dopiero
po sukcesie wszystkich kroków. Kod `0` oznacza sukces, również bez nowych migracji;
niezerowy kod i komunikat na stderr oznaczają błąd. Logi runnera wskazują migrację,
a komunikat błędu moduł i przyczynę. Zachowaj logi zgodnie z zasadami ochrony danych.

Po błędzie zatrzymaj wdrożenie i sprawdź logi, połączenie, uprawnienia oraz stan
schematu i tabeli `default."Migrations"` w docelowej bazie. Jeśli tabela jeszcze
nie istnieje, sprawdź stan schematu bez niej. Ustal, które zmiany rzeczywiście
zostały zastosowane, i napraw przyczynę oraz ewentualny niespójny stan według
procedury dla danej migracji; nie edytuj historii w ciemno. Nie zakładaj rollbacku
całego wdrożenia: wcześniejsze migracje i moduły mogą pozostać zastosowane. Po
weryfikacji uruchom ponownie ten sam krok i kontynuuj dopiero po sukcesie.

FluentMigrator wybrano zgodnie z ADR 0002, aby jawnie pisać migracje niezależnie
od modelu EF Core. EF Core generuje zmiany ze snapshotu modelu; FluentMigrator
wymaga ręcznego utrzymania zgodności modelu i schematu. Wersjonowane skrypty SQL,
np. DbUp, pozwalają używać natywnego SQL PostgreSQL, lecz wymagają ręcznego
utrzymania skryptów. FluentMigrator pozwala pisać migracje w C# w module.

Testy bez bazy: `dotnet test tests/Default.Tests/Default.Tests.csproj`.
Pełny zestaw: `dotnet test netx.slnx`; testy integracyjne wymagają działającego
Dockera i uruchamiają własny kontener PostgreSQL.

## Dokumentacja OpenAPI

W środowisku Development uruchomiony host udostępnia interaktywną dokumentację
Scalar pod adresem `http://localhost:8080/scalar` oraz kontrakt JSON pod adresem
`http://localhost:8080/openapi/v1.json`. Scalar umożliwia wysyłanie żądań do
uruchomionego API. Adresy wymagają dostępu sieciowego do hosta i nie są dostępne
w środowiskach Staging ani Production.

Kompilacja hosta generuje kontrakt Development w pliku
`src/Web/obj/openapi/netx.json`, bez uruchomionej bazy danych i bez migracji.
Po zmianie endpointów wyłącznie w projekcie modułu odśwież plik poleceniem
`dotnet build src/Web/Web.csproj -t:Rebuild`.
Ten ignorowany przez Git plik wynikowy można udostępnić niezależnie od hosta.
Przykładowe polecenie dla agenta: „Przeczytaj `src/Web/obj/openapi/netx.json`
i zaimplementuj klienta endpointów examples”. Warstwa Presentation modułu
Default pokazuje, jak dodawać metadane operacji i przykłady żądań w kolejnych
modułach.

## Korzystanie z API

Po uruchomieniu środowiska utwórz przykładowy rekord:

```bash
curl -X POST http://localhost:8080/default/examples -H 'Content-Type: application/json' -d '{"name":"Przykład"}'
```

Następnie użyj identyfikatora `id` z odpowiedzi, aby odczytać rekord:

```bash
curl 'http://localhost:8080/default/examples/<id>'
```

Inny moduł może odwołać się do projektu `Default`, korzystając wyłącznie z jego
kontraktów `Modules.Defaults.PublicApi`. Po zadeklarowaniu `Default` jako wymaganej
zależności własnego `IModule` może wstrzyknąć `IExampleApi` i użyć go w swoim
serwisie, bez HTTP i dostępu do repozytorium lub kontekstu bazy `Default`:

```csharp
using Modules.Defaults.PublicApi;
using Tools.Results;

// W metodzie serwisu, do którego wstrzyknięto IExampleApi api:
Result<ExampleRecord> creation = await api.CreateAsync("Przykład", cancellationToken);
if (creation.IsFailure)
{
    Console.WriteLine(creation.Errors[0].Code);
    return;
}

Result<ExampleRecord> result = await api.FindByIdAsync(creation.Value.Id, cancellationToken);
if (result.IsSuccess)
{
    Console.WriteLine(result.Value.Name);
}
else
{
    Console.WriteLine(result.Errors[0].Code);
}
```

Tworzenie przez HTTP i `IExampleApi` wykonuje to samo polecenie `CreateExample`.
Host stosuje wspólny filtr do endpointów modułów. Filtr sprawdza ciało żądania
po odczytaniu JSON, jeśli dla tego typu jest zarejestrowany walidator.
Brak pola `name`, wartość `null`, pusty tekst lub same białe znaki
powodują HTTP 400 z odpowiedzią `ValidationProblemDetails` i listą komunikatów
w `errors.name`. Odpowiedź zawiera katalogowy typ walidacji i `traceId`.
Niepoprawny JSON zwraca ogólny problem `400` z bezpiecznym komunikatem, bez
mapy `errors`. Po udanym utworzeniu endpoint zwraca HTTP 201 i nagłówek `Location`.

[Katalog typów problemów HTTP](docs/http-problems/README.md) opisuje typy
przewidziane we wspólnym kontrakcie modułów i sposób ich obsługi przez klienta.

Obie metody `IExampleApi` zwracają `Result<ExampleRecord>`. Wywołanie `CreateAsync`
bez poprawnej nazwy zwraca błąd `Validation` z kodem `example.invalid_name`.
Odczyt nieistniejącego rekordu zwraca `example.not_found` jako `PrimaryError`;
przez HTTP ten błąd ma katalogowy typ problemu, odrębny od `about:blank`
dla nieznanej trasy.

Wyniki `Result<T>` i `Result` udostępniają wszystkie błędy w `Errors`. Dla jednego
błędu `PrimaryError` jest wybierany automatycznie, a dla sukcesu ma wartość `null`.
Przy wielu błędach przypadek użycia wskazuje główny błąd, który musi występować
na pełnej liście, np. `Result.Failure(conflict, [validation, conflict])`.
Wspólne `ErrorProblemResult` dobiera status na podstawie kategorii tego błędu,
a jego typ i tytuł na podstawie kodu w katalogu modułu. Każdy kod przekazywany
do tego mapowania musi mieć definicję typu; brak definicji jest błędem konfiguracji.

## Pipeline poleceń i zapytań

Zachowanie implementuje `IPipelineBehavior<TMessage, TResult>` z przestrzeni nazw
`Tools.Mediation.Abstractions`. `TMessage` to konkretny typ komunikatu, a `TResult`
to `Result<T>` dla `IQuery<T>` i `ICommand<T>` lub `Result` dla `ICommand`.
Zarejestruj zachowanie w DI modułu, obok handlera danego komunikatu.

Poniższa rejestracja dotyczy przykładowego zapytania `GetTitle`.

```csharp
services.AddScoped<IPipelineBehavior<GetTitle, Result<string>>, PreviewTitleBehavior>();
```

Przykładowe zachowanie zwraca tytuł zastępczy dla podglądu. Dla zwykłego odczytu
wywołuje dalszą część pipeline’u i formatuje otrzymany tytuł. Niepowodzenie
zwraca wraz ze wszystkimi błędami.

```csharp
using Tools.Mediation.Abstractions;
using Tools.Results;

internal sealed record GetTitle(bool Preview) : IQuery<string>;

internal sealed class PreviewTitleBehavior : IPipelineBehavior<GetTitle, Result<string>>
{
    public async Task<Result<string>> HandleAsync(
        GetTitle message, PipelineNext<Result<string>> invokeNext, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (message.Preview)
        {
            return Result<string>.Success("Podgląd");
        }

        Result<string> result = await invokeNext();
        return result.IsSuccess ? Result<string>.Success(result.Value.Trim()) : result;
    }
}
```

Pierwsze zarejestrowane zachowanie wchodzi jako pierwsze i kończy pracę jako
ostatnie. Zwrócenie wyniku bez wywołania `invokeNext()` pomija kolejne zachowania
i handler. `invokeNext()` przekazuje ten sam `CancellationToken` do kolejnego
zachowania lub handlera. Wyjątki techniczne i anulowanie docierają do wywołującego.
Pipeline nie ponawia wykonania handlera. Gdy brak zachowań dla komunikatu,
mediator wywołuje jego handler bezpośrednio.

## Nowy moduł z Default

Nowy moduł wydzielaj dla odrębnej odpowiedzialności biznesowej. Funkcję należącą
do istniejącej odpowiedzialności dodaj do istniejącego modułu; `Default` to
przykład do kopiowania, a nie domyślne miejsce na dowolne funkcje.

1. Skopiuj `src/modules/Default` do `src/modules/Orders` (bez katalogów `bin`
   i `obj`). Zmień nazwę `Default.csproj` na `Orders.csproj`, przestrzenie nazw
   `Modules.Defaults` na własne, `DefaultModule` i pozostałe nazwy klas na
   właściwe. Nazwa assembly musi odpowiadać nazwie projektu. Pozostaw jeden
   projekt i podział na Domain, Application, Infrastructure, Presentation oraz
   PublicApi; projekt powinien implementować `IModule` i udostępniać publiczną
   statyczną fabrykę zwracającą `IModule`.
2. Usuń przykładowe funkcje i skopiowane migracje. Przygotuj własne klasy
   migracji FluentMigrator w `Infrastructure/Migrations`.
3. Nadaj modułowi unikalny `Id`, własny schemat i connection string. Dodaj jego
   referencję do `src/Migrations/Migrations.csproj` i wpis w tablicy `modules`
   w `src/Migrations/Program.cs`: fabrykę `IModule`, assembly zawierające jego
   migracje oraz nazwę zmiennej środowiskowej z connection stringiem. Runner
   wybiera moduł po `Id` i skanuje tylko wskazane assembly. Wersje migracji
   muszą być unikalne w obrębie modułu. Nie kopiuj sekretów do repozytorium.
4. Dodaj projekt do rozwiązania i referencję hosta:

   ```powershell
   dotnet sln netx.slnx add src/modules/Orders/Orders.csproj
   dotnet add src/Web/Web.csproj reference src/modules/Orders/Orders.csproj
   ```

   W `src/Web/HostModules.cs` zadeklaruj `ModuleDeclaration.Enabled(OrdersModule.Create())`
   albo świadomie `ModuleDeclaration.Disabled(OrdersModule.Create())`. W
   `RequiredDependencies` wpisz identyfikatory wymaganych modułów. Nieobecna lub
   wyłączona wymagana zależność uniemożliwia uruchomienie hosta. Usunięty projekt
   nie wymaga deklaracji; nie dodawaj automatycznego skanowania do hosta.
5. Przygotuj migrację początkową i uruchom ją osobnym krokiem. Następnie uruchom
   testy i sprawdź ścieżki HTTP oraz PublicApi nowego modułu.

## Weryfikacja i granice izolacji

```powershell
dotnet test tests/Default.Tests/Default.Tests.csproj
dotnet test tests/Architecture.Tests/Architecture.Tests.csproj
dotnet test netx.slnx
```

Pierwsze dwa polecenia nie wymagają Dockera ani bazy. Pełny zestaw, również w
CI, uruchamia integrację z prawdziwym PostgreSQL w kontenerze Testcontainers;
wymaga działającego Dockera i możliwości pobrania obrazów. Testy architektoniczne
sprawdzają projekty w `src/modules`, ich skompilowane typy i zależności oraz
deklaracje hosta w środowiskach Development, Staging i Production. Przy dodaniu
innego środowiska warunkowego należy rozszerzyć tę listę testową. Stosują
konwencję jednej biblioteki na moduł, o nazwie assembly takiej jak plik projektu.

Statyczna analiza nie wykrywa wszystkich zależności runtime (np. refleksji,
dynamicznego ładowania lub konfiguracji). Osobne schematy i connection stringi
same nie ograniczają uprawnień bazy: przed produkcją należy zaprojektować konta,
uprawnienia i bezpieczną konfigurację. Migracje produkcyjne uruchamia operator
jako osobny krok wdrożenia, nie podczas startu hosta.
