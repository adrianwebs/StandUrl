# Integraciones con clave de API

Guía para conectar un servidor externo (por ejemplo la tienda **Urban Groove**) con StandUrl.
El servidor externo —nunca el móvil ni el navegador— llama a StandUrl con una **clave de API** para
crear un dispositivo por cada producto vendido y obtener su URL pública (`https://…/t/{TOKEN}`),
que después se graba en la pegatina NFC.

> Todos los valores de esta guía son de ejemplo. No pegues claves reales en el repositorio, en el chat ni en tickets.

## Conceptos

| Concepto | Qué es |
|---|---|
| **Negocio** | Cuenta de StandUrl a la que pertenecen los dispositivos. Urban Groove será un negocio más. |
| **Clave de API** | Secreto `su_` + 48 caracteres aleatorios. Pertenece a **un** negocio y solo da acceso a los dispositivos de ese negocio. |
| **`externalRef`** | Identificador del producto en el sistema externo (p. ej. `marco-000123`). Es único por negocio y hace que las llamadas sean idempotentes. |

La clave **no se guarda en claro**: StandUrl solo conserva su hash SHA-256 y los 8 primeros caracteres (para reconocerla en un listado).
La clave completa se muestra **una sola vez**, al crearla. Si se pierde, se revoca y se crea otra.

## Direcciones

- **API**: `https://apistandurl.webadir.es` (en los ejemplos, `$API`).
- **URL pública del dispositivo** (`url` en las respuestas): se construye con `App:PublicBaseUrl` y, si no existe, con `App:SiteUrl`
  (variables `App__PublicBaseUrl` / `App__SiteUrl`). En producción `App__SiteUrl` es `https://${DOMAIN}`, es decir
  `https://standurl.webadir.es`, así que la URL sale como `https://standurl.webadir.es/t/{TOKEN}` sin configurar nada más.
  `App__PublicBaseUrl` solo hace falta si algún día se usa otro dominio (p. ej. `https://standurl.com`). La web reenvía `/t/*` a la API.

## 1. Crear el negocio «Urban Groove» (una sola vez)

Hace falta un usuario **superadmin**. Inicia sesión para obtener el token:

```bash
API=https://apistandurl.webadir.es

curl -s -X POST "$API/api/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"email":"admin@ejemplo.com","password":"<tu-contraseña>"}'
# → {"accessToken":"eyJ...","businessId":"...","role":"superadmin", ...}

ADMIN_TOKEN="eyJ...ejemplo"
```

Crea el negocio. StandUrl envía a ese email una contraseña temporal para el panel, así que usa un buzón que controles:

```bash
curl -s -X POST "$API/api/admin/businesses" \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"name":"Urban Groove","email":"tienda@urbangroove.example","sector":"otro","plan":"pro"}'
# → 201 {"id":"3f2b6c1e-0a4d-4c55-9a52-7d5e3c0c1a11","name":"Urban Groove","slug":"urban-groove", ...}

BUSINESS_ID="3f2b6c1e-0a4d-4c55-9a52-7d5e3c0c1a11"
```

## 2. Generar la clave de API

```bash
curl -s -X POST "$API/api/admin/businesses/$BUSINESS_ID/api-keys" \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"name":"Servidor Urban Groove (producción)"}'
```

Respuesta `201` (la única vez que aparece `key`):

```json
{
  "id": "9c1d7a52-61f0-4a8e-8e3b-2f4f0a6d8b10",
  "name": "Servidor Urban Groove (producción)",
  "prefix": "su_Ab3dE",
  "key": "su_Ab3dEfGh1JkLmNoPqRsTuVwXyZ0123456789AbCdEfGhIjKl",
  "createdAt": "2026-12-10T13:00:00Z"
}
```

Guarda `key` directamente en el gestor de secretos o en las variables de entorno del servidor de Urban Groove
(por ejemplo `STANDURL_API_KEY`). No la subas a git.

### Listar y revocar claves

```bash
# Listar (nunca incluye la clave completa; muestra prefix, lastUsedAt y revokedAt)
curl -s "$API/api/admin/businesses/$BUSINESS_ID/api-keys" \
  -H "Authorization: Bearer $ADMIN_TOKEN"

# Revocar: a partir de ese momento la clave devuelve 401
curl -s -X DELETE "$API/api/admin/api-keys/9c1d7a52-61f0-4a8e-8e3b-2f4f0a6d8b10" \
  -H "Authorization: Bearer $ADMIN_TOKEN"
```

Para **rotar** una clave: crea la nueva, despliega el servidor con la nueva y revoca la anterior.

## 3. Usar los endpoints de integración

Todas las llamadas llevan la cabecera `X-Api-Key`. Sin clave, con una clave inexistente, revocada o de un negocio
desactivado, la respuesta es **401**. La clave solo ve y modifica los dispositivos de su negocio.

```bash
STANDURL_API_KEY="su_Ab3dEfGh1JkLmNoPqRsTuVwXyZ0123456789AbCdEfGhIjKl"
```

### `PUT /api/integrations/devices/{externalRef}` — crear o actualizar (idempotente)

```bash
curl -s -i -X PUT "$API/api/integrations/devices/marco-000123" \
  -H "X-Api-Key: $STANDURL_API_KEY" \
  -H "Content-Type: application/json" \
  -d '{"name":"Marco 000123 — Atardecer","destinationUrl":"https://urbangroove.example/cuadros/atardecer","active":true}'
```

- `201 Created` si el dispositivo no existía; `200 OK` si ya existía (se actualizan `name`, `destinationUrl` y `active`,
  y el token **no cambia**). Repetir la misma llamada es seguro.
- `active` es opcional: si se omite, al crear queda activo y al actualizar se conserva el estado.
- Si cambia el destino (o el estado), se invalida la caché de Redis, así que el cambio se nota en el siguiente escaneo.

```json
{
  "id": "5a0e8d3c-7b2f-4f6a-9d1e-0c8b7a6f5e44",
  "externalRef": "marco-000123",
  "token": "k8Tq2WzA",
  "url": "https://standurl.webadir.es/t/k8Tq2WzA",
  "destinationUrl": "https://urbangroove.example/cuadros/atardecer",
  "active": true,
  "createdAt": "2026-12-10T13:05:00Z"
}
```

`url` es lo que hay que grabar en la pegatina NFC.

### `GET /api/integrations/devices/{externalRef}`

```bash
curl -s "$API/api/integrations/devices/marco-000123" -H "X-Api-Key: $STANDURL_API_KEY"
```

Devuelve el mismo objeto que el `PUT`, o `404` si no existe (o pertenece a otro negocio).

### `GET /api/integrations/devices/{externalRef}/stats`

```bash
curl -s "$API/api/integrations/devices/marco-000123/stats" -H "X-Api-Key: $STANDURL_API_KEY"
# → {"totalScans":12,"lastScanAt":"2026-12-09T18:42:11Z"}
```

`lastScanAt` es `null` si todavía no hay escaneos.

### Validaciones y errores

| Código | Cuándo |
|---|---|
| `400` | `externalRef` fuera de `[A-Za-z0-9_.:-]{1,100}`; `name` vacío o de más de 200 caracteres; `destinationUrl` vacía, de más de 2048 caracteres, relativa o con un esquema distinto de `http`/`https` (`javascript:`, `data:`, `file:`, `ftp:`…). |
| `401` | Falta `X-Api-Key`, o la clave no existe, está revocada o el negocio está desactivado. |
| `404` | El dispositivo no existe para el negocio de la clave. |
| `429` | Se supera el límite de peticiones del grupo (por defecto 300 por minuto, global; configurable con `RateLimit:IntegrationsMaxRequestsPerMinute`). |

Los errores `400` llevan `{"error": "…"}` con el motivo.

### Ejemplo en Node.js (servidor de Urban Groove)

```js
const res = await fetch(`${process.env.STANDURL_API}/api/integrations/devices/${encodeURIComponent(ref)}`, {
  method: 'PUT',
  headers: { 'X-Api-Key': process.env.STANDURL_API_KEY, 'Content-Type': 'application/json' },
  body: JSON.stringify({ name, destinationUrl }),
});
if (!res.ok) throw new Error(`StandUrl ${res.status}`);
const { url } = await res.json(); // https://standurl.webadir.es/t/k8Tq2WzA → grabar en la pegatina
```

## Pasos manuales en producción (una sola vez)

1. **Migración**: `AddApiKeysAndDeviceExternalRef` (tabla `ApiKeys`, columna `Devices.ExternalRef` e índice único filtrado).
   La API aplica las migraciones al arrancar (`Database.MigrateAsync()`), así que se aplica sola al desplegar esta versión.
   Haz antes una copia de seguridad de la base de datos.
2. **URL pública**: no hay que añadir ninguna variable; con `App__SiteUrl=https://standurl.webadir.es` (el valor actual) las URLs salen como `https://standurl.webadir.es/t/{TOKEN}`.
3. **Crear el negocio** «Urban Groove» (sección 1) y **generar la clave** (sección 2).
4. Guardar la clave en el servidor de Urban Groove y probar con un `PUT` y un `GET` sobre una referencia de prueba.

## Notas de seguridad

- La clave equivale a una contraseña de servicio: solo en el servidor, nunca en el móvil ni en el front.
- Cada clave se asocia a un único negocio; usa una clave por entorno (producción, pruebas) para poder revocarlas por separado.
- `lastUsedAt` (visible al listar) ayuda a detectar claves sin uso o usos inesperados.
