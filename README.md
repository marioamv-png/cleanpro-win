# Limpiador de Archivos Temporales para Windows

Aplicación nativa de escritorio para Windows (WPF / .NET Framework 64-bit) diseñada para analizar y eliminar archivos temporales de forma segura sin dependencias externas.

## Características principales

- **Análisis previo no destructivo**: calcula el tamaño exacto y cantidad de archivos por categoría antes de borrar nada.
- **Categorías seleccionables**:
  - Archivos temporales del usuario (`%TEMP%`)
  - Temporales del sistema (`C:\Windows\Temp`)
  - Caché de miniaturas e iconos del Explorador (`thumbcache_*.db`, `iconcache_*.db`)
  - Informes de errores de Windows (WER)
  - Caché de navegadores Microsoft Edge y Google Chrome *(solo caché; nunca borra contraseñas, historial ni cookies)*
  - Caché de descargas de Windows Update (`SoftwareDistribution\Download`)
  - Archivos Prefetch de Windows
  - Papelera de reciclaje *(desmarcada por defecto)*
- **Filtro de antigüedad de seguridad**: permite conservar archivos modificados recientemente (`> 1 hora`, `> 24 horas` o `> 7 días`).
- **Protección integrada**:
  - Nunca sigue enlaces simbólicos ni *junction points* (`ReparsePoint`).
  - Omite sin errores los archivos bloqueados o en uso por Windows.
  - Nunca borra las carpetas raíz de sistema, solo su contenido interno.
  - Confirmación explícita antes de iniciar la limpieza.
- **Elevación bajo demanda**: detecta si estás ejecutando como Administrador y ofrece un botón **"Ejecutar como Admin"** para limpiar carpetas del sistema.
- **Buscador de archivos duplicados (SHA-256 en 3 fases)**:
  - Agrupa primero por tamaño exacto, filtra por hash parcial (primeros y últimos 4 KB) y confirma identidad byte a byte con SHA-256 completo.
  - Accesos rápidos (`Descargas`, `Documentos`, `Imágenes`, `Escritorio`, `Mi usuario`) o cualquier carpeta personalizada, con filtro de tamaño mínimo e inclusión opcional de subcarpetas.
  - **Selección inteligente**: conservar el más antiguo, el más reciente o el de ruta más corta, más advertencia si marcas todas las copias de un grupo.
  - **Eliminación segura**: por defecto envía los duplicados a la **Papelera de reciclaje** (con opción de eliminación permanente) y permite abrir la ubicación de cada archivo en el Explorador antes de borrar.
- **Registro de actividad y exportación**: muestra el detalle en tiempo real y permite exportar un reporte `.txt`.

## Cómo ejecutar

Haz doble clic en `LimpiadorTemp.exe` dentro de esta carpeta.

## Cómo recompilar desde el código fuente

Ejecuta en PowerShell:

```powershell
.\build.ps1
```

## Prueba automática segura

Puedes verificar el motor de escaneo y limpieza contra una carpeta temporal aislada (sin tocar tus archivos reales) ejecutando:

```powershell
.\LimpiadorTemp.exe --self-test
```

El resultado se guarda en `self-test-result.txt` y devuelve código de salida `0` si todas las verificaciones pasan.
