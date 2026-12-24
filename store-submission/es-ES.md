# es-ES

## Short description

```text
Ejecute y administre contenedores de Linux en Windows 11 sin escribir comandos. Extraiga imágenes, siga los registros, abra aplicaciones web en el explorador o dé a un agente local de programación con IA un espacio aislado bajo su control. Gratuita, nativa y sin telemetría. Requiere WSL.
```

## Description

```text
PodWin es una aplicación gratuita y nativa de Windows 11 para ejecutar y administrar contenedores de Linux con WSLc, la función de contenedores del Subsistema de Windows para Linux (WSL). WSL es de Microsoft y se instala por separado.

Extraiga una imagen, ejecútela, siga sus registros y ábrala en el explorador sin escribir ni un comando. PodWin le muestra exactamente lo que va a hacer y pregunta antes de descargar, ejecutar, cambiar o eliminar nada.

EJECUTAR Y ADMINISTRAR CONTENEDORES
• Extraer imágenes públicas y ejecutarlas con un nombre, argumentos y un puerto local
• Iniciar, detener, reiniciar y eliminar contenedores
• Copiar un archivo o una carpeta hacia un contenedor o desde él, una vez revisada la copia
• Abrir la página web de un contenedor en el explorador
• Probar una imagen en un espacio aislado sin red (solo en equipos x64 compatibles)
• Eliminar las imágenes, los volúmenes y las redes que ya no necesite

ENCONTRAR PROBLEMAS MÁS RÁPIDO
• Seguir los registros de los contenedores, buscar en ellos y guardarlos
• Ver si un contenedor con comprobación de estado está saludable, no saludable o iniciando
• Ver una instantánea del uso de CPU y memoria
• Ver los eventos de la sesión en tiempo real
• Revisar puertos, montajes y redes. Los valores de las variables de entorno permanecen ocultos hasta que usted los muestre

ESPACIOS AISLADOS PARA AGENTES DE PROGRAMACIÓN CON IA
• Conectar un agente de programación local mediante el Model Context Protocol (MCP)
• Cada espacio aislado es un contenedor de Linux independiente con la red desactivada
• Usted aprueba cada espacio aislado y cada comando. La solicitud de un agente nunca cuenta como su consentimiento
• Detener un espacio aislado con un solo clic, sin más preguntas
• El acceso de los agentes está desactivado de forma predeterminada. Cuando lo activa, solo vale para esa ejecución de PodWin

El aislamiento de estos espacios no se ha verificado de forma independiente.

PRIVADA DE FORMA PREDETERMINADA
PodWin no requiere cuenta, no envía telemetría y solo lee sus contenedores cuando usted lo pide o mientras mantenga activado el uso en vivo. Solo consulta imágenes en un registro cuando usted lo pide y después de que lo permita.

Los registros de diagnóstico permanecen en su equipo y nunca incluyen la salida de los contenedores.

HECHA PARA WINDOWS 11
Diseño Fluent en modo claro, oscuro o de alto contraste. Métodos abreviados de teclado, una paleta de comandos (Ctrl+K) y compatibilidad con lectores de pantalla. Disponible en inglés, alemán, español, francés y japonés.

CONVIENE SABER
• Los discos de su sesión y de sus espacios aislados permanecen en su equipo si desinstala o restablece PodWin. La guía del usuario integrada (en inglés) y el sitio web de PodWin explican cómo eliminarlos.
• PodWin no es un cliente de Docker. No es compatible con la API de Docker ni con Kubernetes.

REQUISITOS DEL SISTEMA
• Windows 11 24H2 (compilación 26100) o posterior, en equipos x64 o Arm64
• WSL 3.0.5 o posterior. Para obtenerlo, ejecute «wsl --update» en un terminal. WSL 3.0.3 y 3.0.4 funcionan con limitaciones.

PodWin está desarrollada por Brian Swiger y publicada por MightyB.
```

## Feature bullets

```text
Extraer imágenes públicas de contenedores
Ejecutar una imagen con un nombre, argumentos y un puerto local
Iniciar, detener, reiniciar y eliminar contenedores y copiar archivos hacia ellos o desde ellos
Abrir la página web de un contenedor en el explorador
Seguir los registros de los contenedores, buscar en ellos y guardarlos
Ver una instantánea del uso de CPU y memoria
Ver los eventos de la sesión en tiempo real
Revisar estado de salud, puertos, montajes y redes
Los valores de las variables de entorno permanecen ocultos hasta que usted los muestre
Eliminar imágenes, volúmenes y redes sin usar
Probar una imagen en un espacio aislado sin red (equipos x64 compatibles)
Dar a un agente local de programación con IA un espacio aislado mediante MCP
Aprobar usted mismo cada espacio aislado y cada comando de un agente
Detener el espacio aislado de un agente con un solo clic
Revisar el cambio exacto antes de confirmarlo
Sin cuenta y sin telemetría
Diseño nativo de Windows 11 en modo claro, oscuro o de alto contraste
Métodos abreviados de teclado y una paleta de comandos (Ctrl+K)
Disponible en inglés, alemán, español, francés y japonés
Guía del usuario integrada que funciona sin conexión (en inglés)
```

## What's new

```text
PodWin 1.6.0 se distribuye a través de Microsoft Store como canal público compatible. La interfaz ya está disponible en inglés, alemán, español, francés y japonés, sigue el idioma de presentación de Windows y usa inglés como alternativa para otros idiomas. Un error al crear una Agent Sandbox ahora se anuncia de manera fiable en la página Agent Sandboxes. Cuando se detiene Logs Follow, PodWin espera brevemente la salida más reciente, por lo que es menos probable que falten las últimas líneas. Los cuadros de consentimiento dejan de mover el foco a Cancelar tres segundos después de enfocar Cancelar por primera vez, por lo que no apartan el foco de donde lo hayan colocado usted o el lector de pantalla. Los cuadros de confirmación para detener, reiniciar y eliminar contenedores, y para quitar y depurar imágenes, ahora se abren con el foco del teclado en Cancelar, la opción predeterminada más segura. Cuando no se reconoce la arquitectura del procesador, PodWin muestra ahora un estado claro y honesto en lugar de un elemento invisible de una lista de comprobación.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 ya no bloquea las versiones más recientes de WSLc ni las compilaciones más recientes de Windows. Requiere el cliente WSLc 3.0.3 o posterior y se ha probado con las versiones de WSLc de la 3.0.3 a la 3.0.5. Tras una detección correcta, PodWin muestra un aviso informativo si el cliente es posterior a 3.0.5 o si la compilación de Windows es más reciente que las que PodWin ha revisado. PodWin de Microsoft Store requiere la compilación 26100 de Windows 11 o posterior y se ejecuta en equipos x64 y Arm64. La restricción del SDK a tres compilaciones no se aplica a funciones de línea de comandos de WSLc como las listas de contenedores, imágenes y volúmenes, los registros y la eliminación de imágenes y volúmenes. Iniciar, detener, reiniciar y eliminar contenedores sigue requiriendo el cliente WSLc 3.0.3 o posterior. Estas acciones, las sesiones propiedad de PodWin, la extracción de imágenes y Agent Sandboxes también requieren todo lo siguiente: la compilación 26100 de Windows 11 o posterior; el SDK de WSLc integrado en PodWin, exactamente en la versión 3.0.3; y el runtime de WSLc instalado 3.0.5 o posterior en las compilaciones 26100 y 26200, o 3.0.3 o posterior en las posteriores. Todas las demás condiciones, incluidos los requisitos de consentimiento y propiedad, se mantienen.
```
