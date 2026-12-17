# es-ES

## Short description

```text
PodWin es una aplicación gratuita para Windows 11 orientada a los contenedores Microsoft WSLc. Usa sesiones propias; examina, filtra, ordena e inspecciona contenedores, imágenes e inventarios de solo lectura; revisa registros y ejecuta Agent Sandboxes MCP locales protegidos por consentimiento, sin telemetría.
```

## Description

```text
Requisitos: PodWin requiere el cliente de Microsoft WSLc 3.0.3 o posterior y ha probado con WSLc 3.0.3, 3.0.4 y 3.0.5. Las versiones más recientes de WSLc no se bloquean. Después de una detección correcta, PodWin muestra un aviso informativo si el cliente WSLc es más reciente que lo probado o si la compilación de Windows es más reciente que las que PodWin ha revisado, y nunca bloquea. PodWin rechaza únicamente las versiones de cliente o runtime de WSLc no disponibles, con formato incorrecto o anteriores a 3.0.3 y muestra el motivo. PodWin se ejecuta en equipos x64 y Arm64 con Windows 11 24H2 (compilación 26100) o posterior. Instale por separado Microsoft WSL 2.9.3 o posterior, el cliente WSLc y el runtime instalado. Las sesiones propias, la extracción de imágenes y Agent Sandboxes son rutas SDK propietarias que requieren la compilación 26100 de Windows 11 o posterior y el runtime de WSLc 3.0.5 o posterior instalado en las compilaciones 26100 y 26200. A partir de la compilación 26300, se requiere el runtime instalado 3.0.3 o posterior. El paquete SDK exacto sigue fijado en 3.0.3. Las acciones normales de contenedores usan la ruta SDK propietaria y mantienen todas las restricciones SDK, además del requisito del cliente WSLc 3.0.3 o posterior. La transmisión de Agent Sandboxes también requiere el runtime de WSLc 3.0.5 o posterior instalado en todas las compilaciones. Las lecturas de rutas CLI y la eliminación de imágenes, redes y volúmenes requieren Windows 11 24H2 (compilación 26100) o posterior y el cliente WSLc 3.0.3 o posterior.

PodWin es una aplicación gratuita y nativa para Windows 11 con diseño Fluent 2 destinada a los contenedores Microsoft WSLc.

INICIO Y SESIONES PROPIAS
Al iniciarse, PodWin comprueba los requisitos previos de WSLc y ofrece orientación de configuración si falta WSLc. Detecta las sesiones WSLc existentes y solo se conecta después de recibir confirmación.

Con consentimiento, PodWin puede crear, reconectar, comprobar el estado y terminar una sesión WSLc dedicada propiedad de PodWin.

CONTENEDORES E IMÁGENES
Examina, filtra y ordena contenedores, inspecciona sus detalles y consulta registros limitados con Follow, incluido WSLc 3.0.5. Abre los puertos loopback publicados en el navegador predeterminado.

Examina el inventario local de imágenes y los detalles de estas. Extrae una imagen a la sesión propiedad de PodWin únicamente después de recibir consentimiento explícito.

Desde la página Images, inicia un contenedor desde una imagen local. Run abre un formulario y te pide revisar y confirmar antes de iniciar nada.

REDES Y VOLÚMENES
Lista e inspecciona redes de solo lectura en una sesión propia de PodWin en ejecución. Examina el inventario y los detalles de los volúmenes y elimina los volúmenes no utilizados con consentimiento; los valores aparecen redactados de forma predeterminada. Volume Delete utiliza la ruta de la CLI y requiere Windows 11 24H2 (compilación 26100) o posterior, y el cliente WSLc 3.0.3 o posterior. PodWin no puede crear volúmenes, quitar volúmenes en uso, forzar la eliminación de volúmenes, limpiar volúmenes ni reclamar espacio en VHDX o del disco.

AGENT SANDBOXES
Un servidor MCP local integrado expone cuatro herramientas para agentes locales de programación con inteligencia artificial. Agent Sandboxes utiliza contenedores privados de sesiones WSLc con la red desactivada. El servidor MCP está desactivado de forma predeterminada. Selecciona Enable MCP for this launch; PodWin pregunta "Enable agent MCP for this launch?" y requiere "Enable for this launch"; la habilitación solo se aplica a esa ejecución. Cada solicitud de creación, ejecución o destrucción requiere una confirmación nueva. PodWin nunca considera que una solicitud de agente sea consentimiento del usuario y no realiza sondeos en segundo plano. Se rechaza un sidecar que se ejecute con una cuenta o elevación de Windows diferente y devuelve "PodWin refused this MCP sidecar." Kill Switch detiene una sandbox exacta con un solo clic y sin cuadro de diálogo de confirmación. El aislamiento no ha sido cualificado de forma independiente; no se declara un aislamiento seguro ni bytes reclamados.

INTERFAZ Y PRIVACIDAD
Ctrl+K abre la paleta de comandos desde cualquier lugar de la ventana principal. Usa Ctrl+1–Ctrl+6 y Ctrl+, para navegar entre páginas. Se incluyen la navegación por teclado y la compatibilidad con lectores de pantalla. Elige Light, Dark o Use Windows setting; la interfaz utiliza Fluent 2 y Mica. Activa o desactiva Start at sign-in en Settings > Updates and startup.

PodWin no envía telemetría. Los diagnósticos permanecen locales, redactados y limitados en tamaño. El disco y el registro de propiedad de la sesión propia y los discos y registros de propiedad de Agent Sandboxes se mantienen fuera del paquete. Los datos de la sesión propia sobreviven a la terminación de la sesión, a la desinstalación y a Reset; los datos de sandbox sobreviven a Destroy, a la desinstalación y a Reset. PodWin nunca los elimina y pueden conservarse los registros de WSLc. Los pasos de eliminación están en la User Guide de la aplicación y en el sitio web de PodWin.

ACERCA DE Y COMPATIBILIDAD
PodWin está desarrollado por Brian Swiger y publicado por MightyB. Esta aplicación no es un cliente Docker: PodWin no declara compatibilidad con Docker API, Kubernetes ni Docker.

Microsoft Store gestiona las actualizaciones.
```

## Feature bullets

```text
Detecta los requisitos previos y las sesiones existentes de WSLc; conéctate solo después de confirmación explícita
Crea, reconecta, comprueba el estado y termina una sesión WSLc propia de PodWin con consentimiento
Conserva discos y registros de propiedad de sesiones propias y sandboxes tras la terminación o Destroy, la desinstalación y Reset
Filtra, ordena e inspecciona contenedores y sus detalles
Consulta registros limitados con Follow, incluido WSLc 3.0.5
Abre puertos loopback publicados en el navegador predeterminado
Examina inventarios y detalles locales de imágenes OCI, extrae con consentimiento o inicia una imagen local con revisión y confirmación
Lista e inspecciona redes de solo lectura en una sesión propia de PodWin en ejecución
Examina inventarios y detalles de volúmenes y elimina volúmenes no utilizados con consentimiento
No permite crear volúmenes, quitar volúmenes en uso, forzar su eliminación, limpiar ni reclamar espacio
Expone cuatro herramientas MCP para Agent Sandboxes privados sin acceso a red
Mantiene el servidor MCP desactivado y exige consentimiento
Exige confirmación nueva para crear, ejecutar y destruir con MCP; las solicitudes de agentes nunca otorgan permiso
Navega con Ctrl+K, Ctrl+1–Ctrl+6 y Ctrl+,
Admite navegación con teclado y lectores de pantalla con los temas Claro, Oscuro y Configuración de Windows
Usa Fluent 2 y Mica en una interfaz de Windows
No envía telemetría y mantiene diagnósticos locales, redactados y limitados
Abre el User Guide integrado
Encuentra los pasos de eliminación en el User Guide y en el sitio web de PodWin
Usa flujos claros centrados en sesiones, inventarios y contenedores de WSLc
```

## What's new

```text
PodWin 1.5.0 admite Arm64 nativo y avisa, sin bloquear, si Windows supera las compilaciones revisadas por PodWin. Si la VM de la sesión WSLc no está disponible, muestra un aviso fijo sin adivinar la causa. Las filas de eventos tienen nombres localizados más breves. La tarjeta de imágenes puede cerrarse y desaparece al actualizar el inventario. El texto de consentimiento, listas permitidas y prueba está traducido al alemán, español, francés y japonés. Estas traducciones fueron verificadas por máquina mediante traducción inversa sin conexión y revisadas por un agente, no por hablantes nativos. PodWin rechaza sesiones propias no cualificadas y muestra motivos honestos. Reconectar, Crear y Eliminar raíz vacía solo aparecen según el estado conservado. Tras eliminar un contenedor, el pie muestra recuentos actualizados y el menú resume motivos solo si ninguna acción está disponible. La eliminación y limpieza de imágenes muestra el uso como frase, por ejemplo Sin uso (0 contenedores). Los fallos de creación de sandboxes se anuncian con un mensaje fijo. Desde la página Images, Run puede iniciar un contenedor desde una imagen local. Run abre un formulario y pide revisar y confirmar antes de iniciar.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 ya no bloquea las versiones más recientes de WSLc ni las compilaciones más recientes de Windows. Requiere el cliente WSLc 3.0.3 o posterior y se ha probado con las versiones de WSLc de la 3.0.3 a la 3.0.5. Tras una detección correcta, PodWin muestra un aviso informativo si el cliente es posterior a 3.0.5 o si la compilación de Windows es más reciente que las que PodWin ha revisado. PodWin de Microsoft Store requiere la compilación 26100 de Windows 11 o posterior y se ejecuta en equipos x64 y Arm64. La restricción del SDK a tres compilaciones no se aplica a funciones de línea de comandos de WSLc como las listas de contenedores, imágenes y volúmenes, los registros y la eliminación de imágenes y volúmenes. Iniciar, detener, reiniciar y eliminar contenedores sigue requiriendo el cliente WSLc 3.0.3 o posterior. Estas acciones, las sesiones propiedad de PodWin, la extracción de imágenes y Agent Sandboxes también requieren todo lo siguiente: la compilación 26100 de Windows 11 o posterior; el SDK de WSLc integrado en PodWin, exactamente en la versión 3.0.3; y el runtime de WSLc instalado 3.0.5 o posterior en las compilaciones 26100 y 26200, o 3.0.3 o posterior en las posteriores. Todas las demás condiciones, incluidos los requisitos de consentimiento y propiedad, se mantienen.
```
