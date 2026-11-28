# Validación de la integración LAN

## Comprobaciones automatizadas

- La suite abre la ventana real WPF, verifica la vista de alta LAN, el modo demo y el panel sin datos, cambia idioma y tema, abre un widget y carga inventario e historial desde SQLite.
- Los informes sanitizados prueban la fusión de datos parciales, estado del trabajo, múltiples unidades AMS, estado de la luz, velocidad y requisitos de autorización. Una nueva impresión descarta el progreso del trabajo anterior.
- El fixture MQTT usa TLS en localhost con un certificado de prueba. Comprueba código incorrecto, huella incorrecta, suscripción, petición de telemetría, respuesta correlacionada por ID, cambio de estado observado, corte de sesión y reconexión.
- La prueba de conexión también adelanta el reloj ocho minutos mientras el broker sigue respondiendo y deja de publicar lecturas. Se conserva una sola sesión MQTT, se marcan las lecturas como desactualizadas, se bloquean los controles basados en ellas y un nuevo informe restablece el estado al día. Un corte real del broker simulado sí activa la reconexión.
- El fixture de cámara comprueba la sesión TLS con huella fija, el formato de autenticación y el enmarcado de la imagen. La cámara física puede depender de la configuración de LAN y del firmware.
- El inventario prueba descuentos de peso transaccionales, correcciones registradas, rechazo de sobreconsumo y deduplicación al importar. El historial prueba reanudación tras abrir la misma base de datos de nuevo, deduplicación y tratamiento de un resultado ausente.

## Comprobación en hardware

1. Conecta una P1S en reposo desde **Ajustes → Conexión LAN**. Comprueba la IP de la pantalla, confirma la huella y verifica que el panel muestra **Conectada por LAN**. Contrasta temperatura de cama y boquilla.
2. Entra en **Cámara** y comprueba que el vídeo se abre automáticamente. Autoriza la huella si es la primera conexión. Abre pantalla completa y vuelve con Escape. Cambia de página y comprueba que al volver el flujo está cerrado.
3. Si la impresora autoriza comandos de terceros, comprueba el control de luz con la impresora en reposo. Contrasta el resultado físico con lo que muestra la telemetría.
4. En una impresión de prueba, contrasta progreso, capas y ranura activa. Prueba pausa, reanudación y un perfil de velocidad admitido. Usa detener solo en una impresión desechable y verifica el diálogo de confirmación.
5. Comprueba que el historial añade un registro de esa impresión al observarla y que la página sigue mostrando el resultado tras reiniciar. Abre un widget durante una impresión y verifica que coincide con el panel.

Cobertura actual de hardware: simulador local en Windows 11. Pendiente la ejecución de estos pasos en una P1S física y la verificación con Windows 10 y varios monitores.

## Decisiones

- Una P1S real por perfil, más las impresoras simuladas en modo demo. Una sesión MQTT alimenta panel y widgets. La cámara usa un flujo independiente bajo demanda.
- El código LAN se guarda mediante DPAPI. La primera conexión recopila solo la huella TLS, sin credenciales. Después de aceptar la huella, la app comprueba el certificado antes de enviar el código. El primer emparejamiento depende de comprobar la dirección en una red de confianza.
- El historial se reconcilia por impresora y por ID de trabajo cuando se informa. Cuando falta el ID se usa la continuidad del trabajo observado. Un salto a reposo sin resultado explícito se registra como resultado desconocido.
- El inventario guarda consumos y correcciones introducidos por el usuario. Los informes de porcentaje del AMS se muestran por separado porque no proporcionan gramos medidos fiables. El formato de exportación del catálogo incluye el peso actual por bobina.
- Los controles se limitan a pausas, reanudación, parada, luz y perfiles de velocidad. Un ACK del broker MQTT por sí solo no confirma la operación. Los datos desactualizados y la autorización indicada por el firmware bloquean los comandos.
