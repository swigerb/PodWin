# es-ES

## Short description

```text
Ejecute y administre contenedores de Linux en Windows 11 sin escribir comandos. Extraiga imágenes, siga los registros, abra aplicaciones web en el explorador o dé a un agente local de programación con IA un espacio aislado bajo su control. Gratuita, nativa y sin telemetría. Requiere WSL.
```

## Description

```text
PodWin es una aplicación gratuita y nativa de Windows 11 para ejecutar y administrar contenedores de Linux con WSLc, la función de contenedores del Subsistema de Windows para Linux (WSL). WSL es de Microsoft y se instala por separado.

Elija una imagen, ejecútela, siga sus registros y ábrala en el explorador sin escribir ni un comando. PodWin le muestra exactamente lo que va a hacer y pregunta antes de descargar, ejecutar, cambiar o eliminar nada.

EMPEZAR CON RAPIDEZ
• Elegir una imagen inicial comprobada o buscar en un registro público
• Extraer y ejecutar un servicio como NGINX o PostgreSQL en un solo flujo
• Guardar la configuración de ejecución como valor preestablecido

EJECUTAR Y ADMINISTRAR CONTENEDORES
• Ejecutar con puertos, valores de entorno, carpetas, volúmenes y una directiva de reinicio
• Iniciar, detener, reiniciar y eliminar contenedores, y abrir sus páginas web en el explorador
• Copiar archivos entre Windows y un contenedor
• Crear redes y volúmenes, y conectar contenedores a una red
• Cargar una imagen guardada desde un archivo (.tar o .tar.gz)
• Probar una imagen en un espacio aislado sin red

ENCONTRAR PROBLEMAS MÁS RÁPIDO
• Ver qué contenedores están en buen estado
• Seguir los registros de los contenedores, filtrarlos, buscar en ellos y guardarlos
• Ver el uso de CPU y memoria en vivo, y los eventos de la sesión en tiempo real
• Revisar puertos, montajes y redes. Los valores de las variables de entorno permanecen ocultos hasta que usted los muestre
• Ver cuánto espacio en disco usan sus sesiones y sus espacios aislados

ESPACIOS AISLADOS PARA AGENTES DE PROGRAMACIÓN CON IA
• Conectar GitHub Copilot, Visual Studio Code, Claude Desktop u otro agente mediante el Model Context Protocol (MCP)
• Cada espacio aislado es un contenedor de Linux independiente con la red desactivada
• Usted aprueba cada espacio aislado y cada comando. La solicitud de un agente nunca cuenta como su consentimiento
• Detener un espacio aislado con un solo clic, sin más preguntas
• El acceso de los agentes está desactivado de forma predeterminada. Cuando lo activa, solo vale para esa ejecución de PodWin

El aislamiento de estos espacios no se ha verificado de forma independiente.

PRIVADA DE FORMA PREDETERMINADA
PodWin no requiere cuenta, no envía telemetría y solo lee sus contenedores cuando usted lo pide o mientras mantenga activado el uso en vivo. Solo consulta imágenes en un registro cuando usted lo pide y antes indica qué registro es.

Los registros de diagnóstico permanecen en su equipo y nunca incluyen la salida de los contenedores.

HECHA PARA WINDOWS 11
Diseño Fluent en modo claro, oscuro o de alto contraste. Métodos abreviados de teclado, una paleta de comandos (Ctrl+K) y compatibilidad con lectores de pantalla. Disponible en inglés, alemán, español, francés y japonés.

CONVIENE SABER
• Los discos de su sesión y de sus espacios aislados permanecen en su equipo si desinstala o restablece PodWin. La guía del usuario integrada (en inglés) y el sitio web de PodWin explican cómo eliminarlos.
• PodWin no es un cliente de Docker. No es compatible con la API de Docker ni con Kubernetes.

REQUISITOS DEL SISTEMA
• Windows 11 24H2 (compilación 26100) o posterior, en equipos x64 o Arm64
• WSL 3.0.5 o posterior. Para obtenerlo, ejecute «wsl --update» en un terminal. WSL 3.0.3 y 3.0.4 funcionan con limitaciones. Algunas funciones requieren WSL 3.1.0 o posterior.

PodWin está desarrollada por Brian Swiger y publicada por MightyB.
```

## Feature bullets

```text
Elegir entre imágenes iniciales comprobadas o buscar en un registro público
Extraer y ejecutar un servicio en un solo flujo
Ejecutar con puertos, valores de entorno, carpetas, volúmenes y una directiva de reinicio
Guardar la configuración de ejecución como valores preestablecidos
Iniciar, detener, reiniciar y eliminar contenedores
Abrir la página web de un contenedor en el explorador
Copiar archivos entre Windows y un contenedor
Ver qué contenedores están en buen estado
Seguir los registros de los contenedores, filtrarlos, buscar en ellos y guardarlos
Ver el uso de CPU y memoria en vivo
Ver los eventos de la sesión en tiempo real
Crear redes y volúmenes
Eliminar imágenes, volúmenes y redes sin usar
Ver cuánto espacio en disco usan las sesiones y los espacios aislados
Probar una imagen en un espacio aislado sin red
Dar a un agente local de programación con IA un espacio aislado y aprobar cada comando
Sin cuenta y sin telemetría
Diseño nativo de Windows 11 en modo claro, oscuro o de alto contraste, legible con texto al 200 %
Disponible en inglés, alemán, español, francés y japonés
Guía del usuario integrada que funciona sin conexión (en inglés)
```

## What's new

```text
PodWin 2.0.2 le dice por qué ha fallado algo y qué puede hacer a continuación.

• Cuando falla la ejecución de un contenedor, PodWin muestra el paso, el motivo si se conoce y el mensaje original de WSLc. También comprueba si ha quedado un contenedor.
• Abra el nuevo registro con un botón situado en la parte inferior de la ventana. Puede buscar en él, filtrarlo y copiar o exportar entradas. El registro permanece en su equipo, y PodWin quita los secretos y los datos personales que reconoce.
• El formulario de ejecución avisa cuando una imagen inicial se detendría de inmediato y muestra un ejemplo para que siga en ejecución.
• Al buscar y extraer imágenes se explica con más claridad qué ha ocurrido, por ejemplo, cuando no hay conexión.
• Los formularios de redes y volúmenes muestran cada error una sola vez, junto a su campo, y le llevan a ese campo.
• Cuando desconecta un contenedor de su última red, la advertencia aparece ahora en primer lugar.
• Los detalles del contenedor muestran un código de salida solo cuando el contenedor ha terminado.
• Las imágenes iniciales, los interruptores y los valores de CPU siguen su idioma y su formato de números.
• Con un tamaño de texto del 200 %, se ven completos más mensajes y listas, y el uso en vivo y los eventos conservan espacio para sus datos.
```

## Previous release notes (2.0.1)

```text
PodWin 2.0.1 se publicó en Microsoft Store con estas notas:

PodWin 2.0 facilita encontrar, ejecutar y administrar contenedores.

• Empiece con una lista de imágenes iniciales seguras o busque en un registro. PodWin solo se pone en contacto con un registro después de que usted lo permita.
• Extraiga y ejecute un servicio como NGINX o PostgreSQL en un solo flujo. Usted revisa cada paso.
• Ejecute contenedores con más puertos, valores de entorno, carpetas, volúmenes y una directiva de reinicio, y guarde la configuración como valor preestablecido.
• Configure su primera sesión con una sola confirmación. Cambie de sesión sin desconectarse primero.
• Cree redes y volúmenes, y conecte contenedores a una red.
• Cargue una imagen guardada desde un archivo y pruebe una imagen en un espacio aislado sin red, en equipos x64 y Arm64.
• Vea el estado de salud de un contenedor, copie archivos hacia y desde un contenedor, observe el uso de CPU y memoria en directo y filtre los registros.
• Vea cuánto espacio en disco usan las sesiones y los espacios aislados, y quite de una vez los datos conservados de varios espacios aislados.
• Conecte GitHub Copilot, Visual Studio Code o Claude Desktop con una configuración lista para usar.
• Las listas y los cuadros de diálogo siguen siendo legibles con un tamaño de texto del 200 %.
```
