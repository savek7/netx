# Typy problemów modułu Default

[Katalog typów problemów HTTP](README.md)

## Brak obiektu Example

| Pole | Wartość |
| --- | --- |
| Kod błędu | `example.not_found` |
| `type` | [`https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#brak-obiektu-example`](#brak-obiektu-example) |
| `title` | `Example not found` |
| Status HTTP | `404 Not Found` |
| Warunek | `GET /default/examples/{id}` pasuje do trasy, ale przypadek użycia nie znajduje obiektu o podanym identyfikatorze. |

Klient może wyświetlić informację o braku obiektu i sprawdzić jego identyfikator.
Nieznana trasa również daje `404`, z typem [`about:blank`](README.md#problemy-ogólne).

Przykładowa odpowiedź dla identyfikatora, któremu nie odpowiada żaden obiekt.

```json
{
  "type": "https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#brak-obiektu-example",
  "title": "Example not found",
  "status": 404,
  "traceId": "0HNEXAMPLE:00000003"
}
```

## Niepoprawna nazwa Example

| Pole | Wartość |
| --- | --- |
| Kod błędu | `example.invalid_name` |
| `type` | [`https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#niepoprawna-nazwa-example`](#niepoprawna-nazwa-example) |
| `title` | `Invalid example name` |
| Status HTTP | `400 Bad Request` |
| Warunek | Przypadek użycia tworzenia obiektu zwraca `example.invalid_name` jako główny błąd, gdy nazwy brakuje, jest pusta lub zawiera wyłącznie białe znaki. |

Podaj nazwę zawierającą co najmniej jeden znak inny niż biały. Jeśli warstwa
HTTP przypisze komunikat do pola `name`, odpowiedź zawiera go w `errors.name`.
Gdy dane odrzuci filtr przed uruchomieniem przypadku użycia, klient otrzyma
wspólny typ [walidacji żądania](README.md#walidacja-zadania).
