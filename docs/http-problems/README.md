# Katalog typów problemów HTTP

Katalog opisuje typy problemów przewidziane we [wspólnym kontrakcie HTTP](../adr/0004-http-response-contract.md).
Odpowiedzi z ciałem problemu mają format `application/problem+json`.
Klient rozpoznaje typ projektu po pełnej wartości `type`. Adres prowadzi do
opisu przeznaczonego dla człowieka. `title` i opcjonalne `detail` można
wyświetlić użytkownikowi. `traceId` pozwala powiązać odpowiedź z logami.

Adresy własnych typów wskazują pliki w publicznym repozytorium na gałęzi
`main`. Ścieżki i kotwice użyte w tych adresach są częścią kontraktu.

## Typy modułów

- [Default](default.md)

<a name="walidacja-zadania"></a>

## Walidacja żądania

| Pole | Wartość |
| --- | --- |
| `type` | [`https://github.com/savek7/netx/blob/main/docs/http-problems/README.md#walidacja-zadania`](#walidacja-zadania) |
| `title` | `One or more validation errors occurred.` |
| Status HTTP | `400 Bad Request` |
| Warunek | Odczytane dane żądania naruszają co najmniej jedną regułę walidacji przed uruchomieniem endpointu. |

`errors` to mapa ścieżek pól w kontrakcie JSON na listy komunikatów.
Ścieżki używają nazw serializowanych i zachowują indeksy kolekcji, np.
`osoby[1].pesel`. Klient może wyświetlić wszystkie komunikaty przy
odpowiednich polach, poprawić dane i ponowić żądanie.

Przykładowa odpowiedź na `POST /default/examples` z poprawnym składniowo
ciałem JSON `{}`, w którym brakuje pola `name`.

```json
{
  "type": "https://github.com/savek7/netx/blob/main/docs/http-problems/README.md#walidacja-zadania",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "traceId": "0HNEXAMPLE:00000001",
  "errors": {
    "name": ["'Name' must not be empty."]
  }
}
```

## Problemy ogólne

Jeśli `type` ma wartość `about:blank`, znaczenie wynika ze statusu HTTP.
Klient rozpoznaje problem po parze `type` i status. Tytuły w tabeli odpowiadają
standardowym nazwom statusów. [RFC 9457, sekcja 4.2.1](https://www.rfc-editor.org/rfc/rfc9457.html#section-4.2.1)

| `type` | `title` | Status HTTP | Przykładowy warunek | Reakcja klienta |
| --- | --- | --- | --- | --- |
| `about:blank` | `Bad Request` | `400` | Host nie może odczytać niepoprawnego JSON. | Popraw składnię ciała żądania. |
| `about:blank` | `Not Found` | `404` | Host nie znajduje żądanej trasy. | Sprawdź adres endpointu. |
| `about:blank` | `Method Not Allowed` | `405` | Trasa nie obsługuje użytej metody HTTP. | Sprawdź nagłówek `Allow`. |
| `about:blank` | `Internal Server Error` | `500` | Wystąpił nieprzechwycony wyjątek. | Podaj `traceId` przy zgłaszaniu awarii. |

Przykładowa odpowiedź na `POST /default/examples` z niepoprawnym JSON
`{"name":`. Błąd odczytu ma status `400`, ogólny typ i ciało bez mapy
`errors`.

```json
{
  "type": "about:blank",
  "title": "Bad Request",
  "status": 400,
  "detail": "The request body could not be read.",
  "traceId": "0HNEXAMPLE:00000002"
}
```

Dla porównania odczyt brakującego obiektu zwraca
[własny typ `example.not_found`](default.md#brak-obiektu-example) ze statusem
`404`.
