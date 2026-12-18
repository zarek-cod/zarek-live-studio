# Catálogo de investigación de voces de anime

**Verificación documental:** 18 de diciembre de 2026. **Manifiesto v1:** [anime-catalog-v1.json](../../models/manifests/anime-catalog-v1.json).

| Resultado | Cantidad |
|---|---:|
| Franquicias consultadas | 44 |
| Personajes consultados | 232 |
| Personajes de las seis franquicias prioritarias | 85 |
| Personajes con al menos una ficha de modelo | 75 |
| Personajes sin una ficha documentada en esta revisión | 157 |
| Fichas candidatas | 79 |
| Fichas que declaran entrenamiento con español latinoamericano | 13 |
| Modelos de personajes autorizados para este proyecto | 0 |
| Modelos de personajes descargados, instalados o ejecutados | 0 |
| Voces de personajes con evaluación auditiva propia | 0 |

Las cifras se refieren al catálogo de personajes. Los motores y voces naturales de la Fase 02 se documentan por separado en el [informe de la fase](../test-reports/phase-02-report.md).

## Método

- Se buscaron nombres de personajes en grupos de hasta cinco por consulta en las veinte franquicias principales. Se consultaron también dos personajes de cada franquicia adicional solicitada. Las búsquedas combinaron el nombre del anime y `RVC` con variantes del nombre, `latino`, `Spanish` y, cuando aportó resultados, el idioma declarado.
- Se priorizaron los listados públicos y se contrastó la procedencia de varias fichas con historiales de publicación, árboles de archivos y tarjetas de modelos. El catálogo conserva una selección de fichas por personaje. Se anotó si una ficha solo pudo leerse en el índice de búsqueda y se excluyeron coincidencias que correspondían a otra voz. [Voice Models](https://voice-models.com/) · [Hugging Face](https://huggingface.co/models?pipeline_tag=audio-to-audio) · [Weights.gg](https://www.weights.gg/)
- Se revisaron las referencias de [RVC](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI) y [Applio](https://github.com/IAHispano/Applio) para identificar qué describen sus motores. Se contrastó el origen del doblaje y el licenciamiento declarado con fuentes primarias disponibles. Un ejemplo de lo segundo es [JackAICovers/RVC](https://huggingface.co/JackAICovers/RVC), cuya ficha declara CC BY-NC-SA 4.0 para su colección. Esa declaración no aporta por sí sola evidencia de consentimiento o de derechos suficientes sobre las grabaciones subyacentes.
- La investigación consultó únicamente metadatos públicos. No se descargaron pesos ni paquetes, no se extrajeron audios, no se enviaron grabaciones a servicios externos y no se publicaron muestras. Los tamaños, las frecuencias y las variantes reproducen declaraciones de las fichas cuando constan. `null` indica dato sin determinar. Un nombre de cuenta de publicación no demuestra autoría original.

## Evaluación de las franquicias prioritarias

| Franquicia | Hallazgos |
|---|---|
| Dragon Ball | Las fichas de Goku, Vegeta y Goku Black declaran RVC v2 y español latino. El historial de Gohan adulto identifica un archivo RVC v2 y la interpretación referida. La procedencia del dataset y el permiso aplicable quedaron pendientes. [Goku](https://voice-models.com/model/99V) · [Vegeta](https://new.voice-models.com/model/9aB) · [Goku Black](https://new.voice-models.com/model/9au) · [Gohan](https://huggingface.co/juuxn/RVCModels/commits/644a3adcd8c2f2d18957ee61689651c1393e51d8?p=11) |
| SPY x FAMILY | Anya y Yor tienen fichas RVC v2/Ov2 con RMVPE en español latino. Declaran audio extraído del anime y marcan el enlace original como 404. Los enlaces alternativos quedaron sin comprobar. Loid tiene una ficha de doblaje indonesio. El doblaje latino oficial permite comprobar que existe esa interpretación, pero no otorga permisos al checkpoint comunitario. [Anya](https://voice-models.com/model/1qZgJqGC1A6) · [Yor](https://voice-models.com/model/1qSMbVVgTU2) · [Loid](https://voice-models.com/model/1rxMpXlJy2R) · [Doblaje oficial](https://www.crunchyroll.com/es-es/news/guides/2022/4/13/conoce-a-las-voces-protagonistas-del-doblaje-latino-de-spy-x-family-y-su-fecha-de-estreno) |
| Naruto y Boruto | Se documentó una ficha de Naruto en castellano con un ZIP de 103 MB y una de Madara en español latino que atribuye el audio de origen a un videojuego. Se registraron además fichas de Sakura y Orochimaru en otros idiomas. [Naruto](https://huggingface.co/Gonzaluigi/Modelos-RVC-Castellano/tree/855259057c92e87f31f269f2bf199779d106e07f) · [Madara](https://voice-models.com/model/9nT) |
| Demon Slayer | Se documentaron, entre otras, una ficha japonesa de Tanjiro y una inglesa de Nezuko. La ficha de Nezuko declara diálogo de episodios. Las fuentes de doblaje sirven para identificar el elenco latino, sin verificar un checkpoint correspondiente. [Tanjiro](https://voice-models.com/model/1sAKtExoYZw) · [Nezuko](https://voice-models.com/model/1nIcvxAAWBH) · [Doblaje oficial](https://www.crunchyroll.com/es/news/features/2024/5/4/ccxp-mexico-2024-doblaje-latino-demon-slayer-kimetsu-no-yaiba) |
| Jujutsu Kaisen | Las fichas de Yuji y Sukuna declaran doblaje latino, RVC v2, TITAN y RMVPE. La ficha seleccionada de Gojo declara japonés. No se acreditaron permisos sobre esos modelos ni se evaluó su pronunciación en español. [Yuji](https://voice-models.com/model/1vNSZBXLtJ1) · [Sukuna](https://voice-models.com/model/1yezxRIinRb) · [Gojo](https://voice-models.com/model/1ntfr5panFt) |
| One Piece | La ficha seleccionada de Luffy indica doblaje inglés de 4Kids. Las fichas de Zoro, Sanji, Nami y Usopp indican japonés. La ficha de Brook indica inglés. La búsqueda latina también devolvió resultados del reparto de la adaptación de imagen real, ajenos al modelo de la serie animada. [Luffy](https://voice-models.com/model/9VI) · [Zoro](https://voice-models.com/model/1uzWGt6JWGF) · [Sanji](https://voice-models.com/model/1nK0UmY2JLT) · [Nami](https://voice-models.com/model/1ngkFIeXO3A) · [Anime en español](https://www.crunchyroll.com/es/series/GRMG8ZQZR/one-piece) |

## Estado de instalación y alcance de los datos

- **Permisos sin verificar (`permissionsUnverified`)** significa que se localizó al menos una ficha, sin evidencia suficiente para habilitar instalación o uso público. **Sin modelo localizado (`noFound`)** significa que la búsqueda documentada no dio una ficha incorporada al inventario. El índice de los proveedores cambia y puede omitir modelos o usar nombres distintos.
- Cada candidato conserva sus propios campos de procedencia y evaluación. `sourceUnavailable` señala una fuente de pesos no corroborada, incluyendo el 404 declarado de Anya y Yor. `indexedOnly` señala que se pudo leer la ficha indexada, aunque no se pudo reabrir directamente. El nivel del personaje conserva el estado de permisos en esos casos.
- El estado de seguridad sigue sin verificar. Los tamaños publicados carecen de confirmación local, no se pudo determinar SHA-256 de los paquetes y todas las pruebas de ejecución quedaron **NOT RUN**. `generationLanguage` queda sin determinar. Los valores de `trainingLanguage` describen el material declarado de entrenamiento y no certifican la pronunciación del audio resultante. En RVC, el idioma se origina en el audio base y la conversión puede afectar su inteligibilidad.
- El archivo de investigación contiene referencias a fichas. Ninguna entrada autoriza una descarga del gestor. Para aprobar un paquete se requiere evidencia de derechos para el uso previsto y validación técnica del formato, la procedencia y la integridad. Las fuentes comunitarias se conservan como referencias bloqueadas. No se contabilizan muestras del proveedor como ensayos del proyecto.

## Opciones originales para español latino

- Los motores naturales existentes permiten configurar perfiles propios a partir de voces ya preparadas en español. Variar ritmo, tono y volumen permite diseñar perfiles como narrador expresivo, antagonista grave o guerrero enérgico con identidades originales. Sus voces y resultados se registran en los [benchmarks de Fase 02](../test-reports/phase-02-voice-benchmarks.md).
- **Saisho Utane** es una pista externa de voz original. El publicador declara datos propios y CC BY 4.0 con atribución. El árbol publica pesos `.pth` de 57,6 MB y un índice de 278 MB. Quedó pendiente corroborar su procedencia, el idioma de entrenamiento y la aceptación del formato por el importador antes de usarlo. No se descargó como parte de esta investigación. [Ficha](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC) · [Archivos](https://huggingface.co/Saisho-Utane/Saisho-Model-RVC/tree/main)
- **Qwen3-TTS VoiceDesign de 1.7B** publica pesos safetensors bajo Apache-2.0 y declara generación en español y control expresivo por descripción. Es una posible vía para diseñar voces nuevas sin muestras de doblaje. La variante latinoamericana y la latencia local quedan pendientes de medición para este candidato. [Ficha del modelo](https://huggingface.co/Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign)
- Como referencia comercial de procedencia, [ElevenLabs describe voces construidas con grabaciones licenciadas](https://elevenlabs.io/docs/overview/capabilities/voices). Sus servicios alojados no se usaron para la biblioteca local.

## Inventario de personajes

El estado figura en la columna que contiene el personaje. Las referencias de cada ficha y los campos de investigación están en el manifiesto. La tabla de candidatos enlaza las fichas de los 75 personajes con resultados.

| Franquicia | Permisos sin verificar | Sin modelo localizado |
|---|---|---|
| Dragon Ball | Goku, Vegeta, Gohan, Piccolo, Goku Black | Goten, Trunks, Broly, Freezer, Cell, Majin Buu, Zamasu, Bills, Whis, Jiren, Krilin, Bulma, Androide 18, Androide 17, Gogeta, Vegito |
| SPY x FAMILY | Anya Forger, Yor Forger, Loid Forger | Becky Blackbell, Damian Desmond, Yuri Briar, Fiona Frost, Franky Franklin, Narrador |
| Naruto y Boruto | Naruto Uzumaki, Sakura Haruno, Madara Uchiha, Orochimaru | Sasuke Uchiha, Kakashi Hatake, Itachi Uchiha, Obito Uchiha, Pain, Hinata Hyuga, Gaara, Jiraiya, Minato Namikaze, Shikamaru Nara, Boruto Uzumaki |
| Demon Slayer | Tanjiro Kamado, Nezuko Kamado, Mitsuri Kanroji, Muzan Kibutsuji, Akaza | Zenitsu Agatsuma, Inosuke Hashibira, Kyojuro Rengoku, Giyu Tomioka, Shinobu Kocho, Muichiro Tokito, Tengen Uzui |
| Jujutsu Kaisen | Satoru Gojo, Yuji Itadori, Ryomen Sukuna, Yuta Okkotsu, Toji Fushiguro, Choso, Mahito | Megumi Fushiguro, Nobara Kugisaki, Maki Zenin, Suguru Geto, Kento Nanami |
| One Piece | Monkey D. Luffy, Roronoa Zoro, Sanji, Nami, Usopp, Brook | Nico Robin, Tony Tony Chopper, Franky, Jinbe, Portgas D. Ace, Shanks, Trafalgar Law, Gol D. Roger, Doflamingo, Kaido |
| Attack on Titan | Eren Jaeger, Mikasa Ackerman, Armin Arlert, Levi Ackerman | Erwin Smith, Hange Zoe, Reiner Braun, Zeke Jaeger, Sasha Braus |
| My Hero Academia | Izuku Midoriya, Katsuki Bakugo | Shoto Todoroki, All Might, Ochaco Uraraka, Shota Aizawa, Endeavor, Hawks, Dabi, Himiko Toga, Tomura Shigaraki |
| Pokémon | Ash Ketchum, Serena, Dawn | Misty, Brock, Jessie, James, Meowth, Liko, Profesor Oak, Narrador |
| Death Note | Light Yagami, L, Ryuk, Misa Amane | Near, Mello |
| One Punch Man | — | Saitama, Genos, Tatsumaki, Fubuki, Garou, King, Bang |
| Chainsaw Man | Denji, Power, Makima | Aki Hayakawa, Kobeni Higashiyama, Himeno, Pochita |
| Bleach | Ichigo Kurosaki, Rukia Kuchiki | Orihime Inoue, Sosuke Aizen, Kenpachi Zaraki, Byakuya Kuchiki, Toshiro Hitsugaya |
| Hunter x Hunter | Gon Freecss | Killua Zoldyck, Kurapika, Leorio, Hisoka, Chrollo, Meruem |
| Black Clover | — | Asta, Yuno, Noelle Silva, Yami Sukehiro, Julius Novachrono, Mereoleona |
| Solo Leveling | Sung Jinwoo | Cha Hae-In, Yoo Jinho, Go Gunhee, Choi Jong-In |
| Frieren | Frieren, Fern | Stark, Himmel, Flamme, Serie |
| Re:Zero | Emilia, Rem, Ram, Echidna | Subaru Natsuki, Beatrice |
| KonoSuba | Kazuma, Aqua, Megumin | Darkness, Yunyun |
| Blue Lock | — | Yoichi Isagi, Meguru Bachira, Rin Itoshi, Seishiro Nagi, Shoei Barou, Jinpachi Ego |
| Tokyo Ghoul | Ken Kaneki | Touka Kirishima |
| Tokyo Revengers | — | Takemichi Hanagaki, Manjiro Sano |
| Sword Art Online | — | Kirito, Asuna |
| Fairy Tail | Lucy Heartfilia | Natsu Dragneel |
| Fullmetal Alchemist | — | Edward Elric, Alphonse Elric |
| Los siete pecados capitales | Meliodas | Ban |
| Los Caballeros del Zodiaco | — | Seiya de Pegaso, Shiryu de Dragón |
| Yu-Gi-Oh! | Yugi Muto, Seto Kaiba | — |
| Digimon | Agumon | Tai Kamiya |
| Doraemon | Doraemon, Nobita Nobi | — |
| Sailor Moon | Usagi Tsukino | Mamoru Chiba |
| Inuyasha | Inuyasha, Kagome Higurashi | — |
| Mob Psycho 100 | — | Shigeo Kageyama, Arataka Reigen |
| Dr. Stone | — | Senku Ishigami, Taiju Oki |
| Dan Da Dan | — | Momo Ayase, Ken Takakura |
| Kaiju No. 8 | — | Kafka Hibino, Reno Ichikawa |
| Oshi no Ko | Ai Hoshino | Aqua Hoshino |
| The Apothecary Diaries | — | Maomao, Jinshi |
| Classroom of the Elite | — | Kiyotaka Ayanokoji, Suzune Horikita |
| Code Geass | Lelouch vi Britannia | Suzaku Kururugi |
| Evangelion | Shinji Ikari, Asuka Langley Soryu | — |
| Dragon Quest: La aventura de Dai | — | Dai, Popp |
| Haikyuu!! | — | Shoyo Hinata, Tobio Kageyama |
| JoJo's Bizarre Adventure | Dio Brando | Jotaro Kujo |

## Fichas candidatas

El idioma identifica el entrenamiento declarado. En todos los casos se mantiene el estado **Permisos sin verificar**. Los enlaces llevan a fichas documentales.

| Franquicia | Personaje | Idioma | Motor indicado | Ficha |
|---|---|---|---|---|
| Dragon Ball | Goku | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/99V) |
| Dragon Ball | Vegeta | Español latino | RVC v2 | [Voice Models](https://new.voice-models.com/model/9aB) |
| Dragon Ball | Gohan | Sin determinar | RVC v2 | [Hugging Face](https://huggingface.co/juuxn/RVCModels/commits/644a3adcd8c2f2d18957ee61689651c1393e51d8?p=11) |
| Dragon Ball | Piccolo | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1ec) |
| Dragon Ball | Goku Black | Español latino | RVC v2 | [Voice Models](https://new.voice-models.com/model/9au) |
| SPY x FAMILY | Anya Forger | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1qZgJqGC1A6) |
| SPY x FAMILY | Yor Forger | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1qSMbVVgTU2) |
| SPY x FAMILY | Loid Forger | Indonesio | RVC v2 | [Voice Models](https://voice-models.com/model/1rxMpXlJy2R) |
| Naruto y Boruto | Naruto Uzumaki | Castellano | RVC | [Hugging Face](https://huggingface.co/Gonzaluigi/Modelos-RVC-Castellano/tree/855259057c92e87f31f269f2bf199779d106e07f) |
| Naruto y Boruto | Sakura Haruno | Indonesio | RVC v2 | [Voice Models](https://voice-models.com/model/1yxINrMB7q9) |
| Naruto y Boruto | Madara Uchiha | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/9nT) |
| Naruto y Boruto | Orochimaru | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1lHNqYCswZ0) |
| Demon Slayer | Tanjiro Kamado | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1sAKtExoYZw) |
| Demon Slayer | Nezuko Kamado | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1nIcvxAAWBH) |
| Demon Slayer | Mitsuri Kanroji | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1npgbFs1sXw) |
| Demon Slayer | Muzan Kibutsuji | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1osYHO5M51c) |
| Demon Slayer | Akaza | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nrti4qk1VD) |
| Jujutsu Kaisen | Satoru Gojo | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1ntfr5panFt) |
| Jujutsu Kaisen | Yuji Itadori | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1vNSZBXLtJ1) |
| Jujutsu Kaisen | Ryomen Sukuna | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1yezxRIinRb) |
| Jujutsu Kaisen | Yuta Okkotsu | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nuc6BDg2Dr) |
| Jujutsu Kaisen | Toji Fushiguro | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nqAeDDuwe6) |
| Jujutsu Kaisen | Choso | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1pUET9b1k76) |
| Jujutsu Kaisen | Mahito | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nu8mt7uq9u) |
| One Piece | Monkey D. Luffy | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/9VI) |
| One Piece | Roronoa Zoro | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1uzWGt6JWGF) |
| One Piece | Sanji | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nK0UmY2JLT) |
| One Piece | Nami | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1ngkFIeXO3A) |
| One Piece | Usopp | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1m8iVNadMmx) |
| One Piece | Brook | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/b) |
| Attack on Titan | Eren Jaeger | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nzc92fP5wB) |
| Attack on Titan | Eren Jaeger | Ruso | RVC v2 | [Voice Models](https://voice-models.com/model/1m9tnddcMzw) |
| Attack on Titan | Mikasa Ackerman | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nupqZLonGU) |
| Attack on Titan | Armin Arlert | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nzgHiBFqhq) |
| Attack on Titan | Levi Ackerman | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nu5jgvYh24) |
| My Hero Academia | Izuku Midoriya | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/8Si) |
| My Hero Academia | Izuku Midoriya | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1lJGgth0kiQ) |
| My Hero Academia | Katsuki Bakugo | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1py1WWvhWGF) |
| Pokémon | Ash Ketchum | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1vhOSlk6N2x) |
| Pokémon | Serena | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1nSWqYfnGWl) |
| Pokémon | Dawn | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1m5sJOtxsgA) |
| Death Note | Light Yagami | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1xeMtcV8cIp) |
| Death Note | L | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1kZLMGLYNcy) |
| Death Note | Ryuk | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1l0WT38k34K) |
| Death Note | Misa Amane | Sin determinar | RVC | [Voice Models](https://voice-models.com/model/1Lfw4C5f9KT) |
| Chainsaw Man | Denji | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1kQEPqRYQy4) |
| Chainsaw Man | Power | Japonés | GPT-SoVITS | [Voice Models](https://voice-models.com/model/1vfQee54nUU) |
| Chainsaw Man | Makima | Italiano | RVC v2 | [Voice Models](https://voice-models.com/model/1DBWS7lhQ43) |
| Bleach | Ichigo Kurosaki | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/8Ol) |
| Bleach | Rukia Kuchiki | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1lrXRA8pGXG) |
| Hunter x Hunter | Gon Freecss | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1lEA6URf9rA) |
| Solo Leveling | Sung Jinwoo | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1t9BAIjwwf8) |
| Frieren | Frieren | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1qrb1wxDXJL) |
| Frieren | Fern | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1qr9jqtGMCh) |
| Frieren | Fern | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nPCRL3AHVw) |
| Re:Zero | Emilia | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1tE4Oc3FPmm) |
| Re:Zero | Rem | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/9bA) |
| Re:Zero | Ram | Inglés | RVC v2 | [Voice Models](https://v2.voice-models.com/model/9vw) |
| Re:Zero | Echidna | Sin determinar | Sin determinar | [Voice Models](https://voice-models.com/model/1lcNMQhKVeK) |
| KonoSuba | Kazuma | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1mXjSZkFCvU) |
| KonoSuba | Aqua | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/9av) |
| KonoSuba | Megumin | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nBmBpO7fRq) |
| Tokyo Ghoul | Ken Kaneki | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1nobf3PtLlg) |
| Fairy Tail | Lucy Heartfilia | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1nCMynePzkI) |
| Los siete pecados capitales | Meliodas | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1mitiKXVhEH) |
| Yu-Gi-Oh! | Yugi Muto | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/9nQ) |
| Yu-Gi-Oh! | Seto Kaiba | Inglés | RVC v2 | [Voice Models](https://v2.voice-models.com/model/9pw) |
| Digimon | Agumon | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/8RZ) |
| Doraemon | Doraemon | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1y2Aavf5Voq) |
| Doraemon | Nobita Nobi | Italiano | RVC v2 | [Voice Models](https://voice-models.com/model/1liRmXTRxOd) |
| Sailor Moon | Usagi Tsukino | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/9ym) |
| Inuyasha | Inuyasha | Español latino | RVC v2 | [Voice Models](https://voice-models.com/model/1B11Cj2jjQW) |
| Inuyasha | Kagome Higurashi | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1mm1LMOmxB8) |
| Oshi no Ko | Ai Hoshino | Varios | RVC v2 | [Voice Models](https://voice-models.com/model/1nDfylnP5ke) |
| Code Geass | Lelouch vi Britannia | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1mts4xrQOm9) |
| Evangelion | Shinji Ikari | Portugués de Brasil | RVC | [Hugging Face](https://huggingface.co/LonyGohan/ShinjiShinji_Shinji_Ikari_RVC_AI_BR) |
| Evangelion | Asuka Langley Soryu | Sin determinar | RVC v2 | [Voice Models](https://voice-models.com/model/1lQpQYG5BNG) |
| JoJo's Bizarre Adventure | Dio Brando | Inglés | RVC v2 | [Voice Models](https://voice-models.com/model/1pGWQIAwHbi) |
| JoJo's Bizarre Adventure | Dio Brando | Japonés | RVC v2 | [Voice Models](https://voice-models.com/model/1mqyKJUBAwJ) |
