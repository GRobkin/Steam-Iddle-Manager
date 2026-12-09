# Steam Idle Manager

**Español** · [English](README.en.md) · [Português](README.pt-BR.md)

[![Versión](https://img.shields.io/badge/versi%C3%B3n-0.2.0-blue)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![Plataforma](https://img.shields.io/badge/plataforma-Windows%2010%2F11%20x64-0078D6)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8-512BD4)](https://dotnet.microsoft.com/)
[![Estado](https://img.shields.io/badge/estado-beta-orange)](#versión-beta)
[![Licencia](https://img.shields.io/badge/licencia-MIT-green)](LICENSE)

Programa para Windows que juega tus juegos de Steam sin abrirlos (idle), para sumar horas y soltar cromos. También vende tus cromos al instante, convierte en gemas los que no se pueden vender y oculta o muestra a qué estás jugando en tu perfil.

**[⬇ Descargar SteamIdleManager.exe](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe)** (Windows 10/11, 64 bits, no necesita instalación)

<!-- captura -->

## Qué hace

- Suma horas en los juegos que elijas, sin instalar ni abrir los juegos.
- Saca los cromos que te quedan por soltar, con todos los juegos que tienen cromos a la vez.
- Vende cromos y skins grises de CS2 a la mejor oferta de compra, para que la venta sea instantánea.
- Convierte en gemas los cromos que no se pueden vender.
- En español, inglés y portugués.
- Oculta o muestra "Detalles de juego" y "Horas de juego" de tu perfil, sin tocar el resto de la privacidad.
- Se conecta directo a Steam como un cliente más. No usa `steam_api.dll` ni necesita el juego instalado.

## Descarga

1. Descargá [`SteamIdleManager.exe`](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe) desde la última versión. Las versiones anteriores están en [Releases](https://github.com/GRobkin/Steam-Iddle-Manager/releases).
2. Guardalo en una carpeta donde tengas permiso de escritura, por ejemplo el Escritorio o una carpeta propia (no en `Archivos de programa`). El programa guarda ahí la sesión y el idioma.
3. Abrilo. No hace falta instalar nada.

Requisitos: Windows 10 u 11 de 64 bits. El `.exe` pesa unos 71 MB y ya trae todo lo necesario: no hace falta tener .NET, Steam abierto ni los juegos instalados.

### Si Windows muestra "Windows protegió su PC"

Es normal: el `.exe` no está firmado digitalmente (el certificado es pago) y es un programa nuevo, así que Windows SmartScreen no lo conoce. Para abrirlo, hacé clic en **Más información** y después en **Ejecutar de todas formas**. Solo pasa la primera vez.

Por el mismo motivo, algún antivirus puede marcarlo como sospechoso. El código está completo en este repositorio para que cualquiera pueda revisarlo, o compilarlo por su cuenta (ver [Compilar desde el código](#compilar-desde-el-código)).

La primera vez que lo abrís puede tardar unos segundos más, porque descomprime algunos archivos internos. Después abre normal.

## Uso

### Iniciar sesión

Hay dos formas:

- **Usuario, contraseña y Steam Guard.** Después de la contraseña, escribí el código que muestra la app de Steam del celular o el que te llega al correo. Si está mal, el programa te avisa y te pide otro.
- **Código QR.** Escaneá el QR con la app de Steam del celular. No hace falta escribir la contraseña. Si el QR vence, se genera otro solo.

La casilla **Recordar sesión** viene marcada por defecto. Con ella activada, no te vuelve a pedir el login cada vez que abrís el programa.

### Privacidad

Con **Ocultar mi juego**, los demás te ven En línea, pero no ven a qué jugás ni tus horas. **Mostrar (público)** vuelve a dejarlo visible. El programa solo cambia "Detalles de juego" y "Horas de juego".

### Emular juegos (idle)

La tabla muestra tu biblioteca con estas columnas:

| Columna | Qué muestra | Cómo ordenar |
|---|---|---|
| (casilla) | Marca el juego para el idle. Clic en cualquier parte de la fila también la marca. | |
| Icono | Icono del juego | |
| JUEGO | Nombre | A-Z al primer clic |
| APPID | Número de la app en Steam | |
| HORAS | Horas totales jugadas | De mayor a menor al primer clic |
| CROMOS | Cromos que todavía se pueden soltar | De mayor a menor al primer clic |
| ESTADO | En marcha o Detenido | |

Hacé clic en el encabezado de una columna para ordenar. Otro clic invierte el orden.

Botones principales:

- **Marcar todo** y **Desmarcar todo**.
- **Iniciar**: arranca los juegos marcados.
- **Parar**: corta el idle.
- **Iniciar solo con cromos**: corre juntos todos los juegos con cromos por soltar (hasta 32, primero los que tienen más cromos). Cuando un juego termina sus cromos, deja lugar al siguiente. Cuando no queda ninguno, se detiene solo.
- **Actualizar**: vuelve a leer juegos, horas y cromos.

Los cromos se actualizan solos cada 10 minutos y también cuando Steam avisa que llegó algo nuevo al inventario, así que un cromo que cae aparece descontado en unos segundos.

El buscador filtra por nombre o por AppID.

La barra de estado muestra la conexión con Steam, qué está haciendo el idle y cuántos cromos quedan por soltar.

### Vender cromos y skins grises

El botón **$ Vender**, en la barra de arriba, abre la ventana de venta. Al abrirse lee tu inventario (cromos, cromos brillantes y skins grises de CS2) y busca solo las ofertas de compra de cada objeto. Mientras busca ya podés vender lo que tiene precio.

| Columna | Qué muestra |
|---|---|
| OFERTA | Lo que paga el comprador |
| RECIBÍS | Lo que te queda después de las comisiones de Steam |
| GEMAS | Gemas que dan los cromos que no se pueden vender |
| ESTADO | Si se vende al instante, si conviene pasarlo a gemas, o cómo salió la venta |

- **Marcar vendibles** y **Vender marcados**: publica cada objeto al precio que ya ofrece un comprador, así se vende al instante. Después hay que confirmar las ventas en la app de Steam del celular (Confirmaciones → Confirmar todo).
- **Marcar para gemas** y **Convertir en gemas**: convierte los cromos que no se pueden vender (no están en el Mercado o valen menos que el mínimo de tu moneda). No se puede deshacer. Con 1.000 gemas podés armar una Bolsa de gemas y venderla.
- **Retirar publicaciones**: retira todas tus publicaciones activas del Mercado. Los objetos vuelven al inventario y se pueden publicar de nuevo.

La ventana usa la moneda de la billetera de tu cuenta de Steam, con su mínimo y sus comisiones. En monedas sin centavos, como el peso uruguayo, Steam redondea las ofertas hacia arriba, así que el programa publica un paso por debajo para que la venta salga. Los objetos que valen menos que el mínimo de tu moneda no se pueden vender al instante.

### Idioma

El botón con el globo, arriba a la derecha, cambia entre español, inglés y portugués al instante. La primera vez usa el idioma de Windows. La elección queda guardada en `settings.json`, al lado del `.exe`.

## Límites y avisos

- Steam acepta **hasta 32 juegos a la vez**. Si marcás más, se inician los primeros 32.
- Solo se puede "jugar" desde un lugar a la vez. Si abrís un juego en otra PC, el idle se pausa solo y vuelve cuando cerrás ese juego.
- El botón **–** manda el programa a la bandeja, al lado del reloj, y el idle sigue. Para volver a abrirlo, hacé clic en el ícono. La **✕** cierra el programa del todo (antes pide confirmación) y corta el idle.
- Los cromos se leen de la página de insignias de Steam, porque no hay una API para eso. Si Steam cambia esa página, esa parte puede dejar de funcionar.
- La venta usa las consultas internas de la página del Mercado de Steam, que tampoco tiene API pública. Si Steam la cambia, la venta puede dejar de funcionar hasta que se actualice el programa. Si Steam frena las consultas por un rato, la ventana espera sola y sigue.

## Seguridad y datos

- La contraseña se envía solo a los servidores de Steam. El programa no la guarda.
- Con **Recordar sesión** activada, se guarda un token en `sesion.dat`, al lado del `.exe`. El archivo está cifrado con DPAPI de Windows: solo tu usuario de Windows, en esa PC, puede leerlo.
- **Cerrar sesión** borra ese archivo.
- No compartas `sesion.dat`: da acceso a tu cuenta. No lo subas a ningún lado.
- El código es abierto para que cualquiera pueda revisarlo.

## Versión beta

Esta es la versión 0.2.0. Agrega la venta de cromos y skins grises, la conversión a gemas y el nuevo modo cromos con todos los juegos a la vez. Todavía no se probó a fondo con muchas cuentas, así que puede tener errores. Si lo probás y encontrás un problema, contalo en [Issues](https://github.com/GRobkin/Steam-Iddle-Manager/issues).

## Aviso legal

Proyecto no oficial. No tiene relación con Valve ni con Steam. Usalo bajo tu propia responsabilidad.

## Compilar desde el código

Necesitás el [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Desde la raíz del repo:

```bat
dotnet publish src\SteamIdle.App\SteamIdle.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

El ejecutable queda en la carpeta `dist`.

## Estructura del proyecto

| Carpeta | Contenido |
|---|---|
| `src/SteamIdle.Core` | Motor sin interfaz: conexión con Steam, login, idle, cromos, privacidad y Mercado (precios, venta y gemas). Está pensado para correr más adelante sin ventana, en un servidor. |
| `src/SteamIdle.App` | Interfaz gráfica en WPF. Usa el motor de `SteamIdle.Core`. |

Dependencias principales: [SteamKit2](https://github.com/SteamRE/SteamKit) (conexión con Steam) y [QRCoder](https://github.com/codebude/QRCoder) (generación del código QR).

## Hoja de ruta

- Modo consola, para correrlo sin ventana en un servidor.
- Opción para que arranque solo con Windows.

## Licencia

[MIT](LICENSE): podés usar, copiar, modificar y compartir el código, también en otros proyectos, siempre que mantengas el aviso de copyright y la licencia.

El `.exe` incluye librerías de terceros con sus propias licencias, entre ellas SteamKit2 (LGPL-2.1). El detalle está en [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
