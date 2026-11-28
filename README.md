<p align="center">
  <img src="src/BambuPulse.App/Assets/bambu-printer.ico" width="52" alt="">
</p>

<h1 align="center">BambuPulse 2</h1>

<p align="center"><strong>Monitoriza tu Bambu Lab P1S desde el escritorio de Windows.</strong></p>

<p align="center">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-23282D?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-23282D?style=flat-square">
  <img alt="Conexión por LAN" src="https://img.shields.io/badge/conexi%C3%B3n-LAN-2E7860?style=flat-square">
</p>

<p align="center">
  <a href="#conectar-tu-p1s">Conectar tu P1S</a> ·
  <a href="#capturas">Capturas</a> ·
  <a href="#compilar-y-ejecutar">Compilar</a>
</p>

![Panel de BambuPulse con un trabajo en curso, temperaturas y AMS](docs/screenshots/panel.png)

BambuPulse reúne el progreso de impresión, la cámara y el AMS en una app nativa de Windows. Se comunica con la impresora a través de la red local y ofrece **modo demo** para explorar la interfaz sin configurar una P1S.

## Funciones

| Área | Qué puedes hacer |
| --- | --- |
| **Panel** | Ver el progreso, el tiempo restante, las capas, las temperaturas y la tendencia térmica. Durante la impresión, el anillo alterna con una ilustración animada de la P1S que refleja el avance de las capas. |
| **Impresoras y controles** | Editar el nombre, la IP, el código LAN y los permisos del perfil guardado. Si el firmware lo permite, puedes pausar, reanudar, detener con confirmación, controlar la luz y cambiar el perfil de velocidad. |
| **Cámara** | Abrir el vídeo automáticamente al entrar en la pestaña, verlo en su proporción original o a pantalla completa. El flujo se cierra al salir de la pestaña. |
| **AMS e inventario** | Consultar las ranuras y gestionar bobinas, pesos, consumos manuales, filtros e importación y exportación en JSON. |
| **Historial** | Consultar las impresiones observadas desde BambuPulse, filtrar los resultados y exportarlos a CSV. |
| **Widgets y apariencia** | Elegir entre cuatro diseños de widget y personalizar el tema, el color de acento y el idioma de la app. |

## Capturas

<p align="center">
  <img src="docs/screenshots/p1s-animada.png" width="49%" alt="Ilustración animada de la P1S en el panel">
  <img src="docs/screenshots/tema-claro.png" width="49%" alt="Panel en tema claro con la interfaz en inglés">
</p>
<p align="center"><sub>Vista de la P1S durante la impresión · Tema claro en inglés</sub></p>

<p align="center">
  <img src="docs/screenshots/widget-compacto.png" width="235" alt="Widget compacto con progreso y tiempo restante">
  <img src="docs/screenshots/widget-ampliado.png" width="235" alt="Widget ampliado con temperaturas, capas y bobinas">
  <img src="docs/screenshots/widget-resumen.png" width="235" alt="Widget de resumen con tres impresoras de demostración">
</p>
<p align="center"><sub>Widgets compacto, ampliado y de resumen · Capturas con datos de demostración</sub></p>

## Conectar tu P1S

1. Activa **LAN Solo** en la P1S. Consulta en su pantalla la IPv4, el número de serie y el código de acceso LAN.
2. En el PC, abre **Ajustes → Conexión LAN**, introduce esos datos y pulsa **Conectar por LAN**. Comprueba que la dirección coincide con la de la impresora antes de aceptar la huella del certificado.
3. Entra en **Cámara** para abrir el vídeo. La primera vez, BambuPulse pedirá confirmar el certificado de la cámara.
4. Para usar los controles, activa **Habilitar controles de la impresora**. Según el firmware, el acceso de terceros puede requerir **Modo desarrollador** dentro de LAN Solo. [Información de Bambu Lab](https://blog.bambulab.com/updates-and-third-party-integration-with-bambu-connect/)

La versión actual admite **un perfil LAN real**. El panel puede mostrar varias impresoras en el modo demo. La P1S utiliza TCP **8883** para telemetría y **6000** para vídeo. Si cambia de IP, puedes editar el perfil desde **Impresoras → Editar**.

Los ajustes, el inventario y el historial se guardan en `%LOCALAPPDATA%\BambuPulse`. El código LAN se cifra con DPAPI para el usuario de Windows. El inventario usa pesos registrados manualmente y el panel muestra por separado la estimación que informa el AMS.

## Compilar y ejecutar

Necesitas **Windows x64** con el [SDK de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Ejecuta estos comandos desde la raíz del repositorio.

```powershell
dotnet restore BambuPulse.sln
dotnet build BambuPulse.sln -c Release --no-restore
dotnet run --project src/BambuPulse.App -c Release --no-build
```

El ejecutable se genera en `src/BambuPulse.App/bin/Release/net10.0-windows/`. Para ejecutarlo fuera de un equipo con el SDK, usa los runtimes x64 **.NET Desktop Runtime 10** y **ASP.NET Core Runtime 10**.

## Validación y arquitectura

```powershell
dotnet run --project tests/BambuPulse.Checks -c Release --no-build
dotnet run --project tests/BambuPulse.Checks -c Release --no-build -- --loopback
```

La segunda comprobación utiliza un broker MQTT y una cámara simulados en localhost con los puertos 8883 y 6000. Los proyectos se dividen en **App** para WPF y los widgets, **Core** para los modelos y **Infrastructure** para LAN, cámara, SQLite y credenciales. [Verificación LAN](docs/VERIFICACION-LAN.md) · [Auditoría de V1 y arquitectura](docs/AUDITORIA-Y-ARQUITECTURA.md)

BambuPulse es un proyecto independiente. La primera versión se conserva en su repositorio original. [BambuPulse V1](https://github.com/Salakorte/BambuPulse)
