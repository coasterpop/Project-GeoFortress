using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeoFortress
{
    internal static class LauncherI18n
    {
        // Alphabetical order after "auto": Chinese, English, French, Japanese, Portuguese, Russian, Spanish.
        public static readonly string[] LangCodes = new[] { "auto", "zh", "en", "fr", "ja", "pt", "ru", "es" };
        public static readonly string[] LangDisplayNames = new[]
        {
            "Auto (System)",
            "中文（简体）",
            "English",
            "Français",
            "日本語",
            "Português",
            "Русский",
            "Español"
        };

        private static string _activeLang = "en";
        public static string ActiveLang { get { return _activeLang; } }

        public static string DetectSystemLang()
        {
            try
            {
                string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                if (iso == "zh" || iso == "fr" || iso == "ja" || iso == "pt" || iso == "ru" || iso == "es")
                    return iso;
            }
            catch { }
            return "en";
        }

        public static void SetLangSetting(string setting)
        {
            string s = (setting ?? "auto").Trim().ToLowerInvariant();
            if (s == "zh" || s == "en" || s == "fr" || s == "ja" || s == "pt" || s == "ru" || s == "es")
                _activeLang = s;
            else
                _activeLang = DetectSystemLang();
        }

        // Table: en -> { zh, fr, ja, pt, ru, es }
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // Home
            { "Play", new[] { "开始游戏", "Jouer", "プレイ", "Jogar", "Играть", "Jugar" } },
            { "Settings", new[] { "设置", "Paramètres", "設定", "Configurações", "Настройки", "Ajustes" } },
            { "Data & Saves", new[] { "数据与存档", "Données", "データ・セーブ", "Dados e Saves", "Данные и сейвы", "Datos y partidas" } },
            { "Ready to play", new[] { "准备就绪", "Prêt à jouer", "プレイ可能", "Pronto para jogar", "Готово к запуску", "Listo para jugar" } },
            { "Checking game files...", new[] { "正在检查游戏文件…", "Vérification des fichiers…", "ファイルを確認中…", "Verificando arquivos…", "Проверка файлов игры…", "Comprobando archivos…" } },
            { "Checking GPU...", new[] { "正在检测显卡…", "Détection du GPU…", "GPUを確認中…", "Verificando GPU…", "Проверка видеокарты…", "Detectando GPU…" } },
            { "Select your disc backup to install", new[] { "请选择光盘镜像或文件夹进行安装", "Sélectionnez votre copie du jeu", "ディスクデータを選択してインストール", "Selecione seu disco para instalar", "Выберите образ или папку с игрой", "Selecciona tu copia para instalar" } },
            { "System Check", new[] { "系统检测", "Diagnostic", "システム診断", "Diagnóstico", "Проверка системы", "Diagnóstico" } },
            { "Check for updates", new[] { "检查更新", "Vérifier les mises à jour", "更新を確認", "Verificar atualizações", "Проверить обновления", "Buscar actualizaciones" } },
            { "Updates", new[] { "更新", "Mises à jour", "更新", "Atualizações", "Обновления", "Actualizaciones" } },
            { "PROFILE", new[] { "预设", "PROFIL", "プロファイル", "PERFIL", "ПРОФИЛЬ", "PERFIL" } },
            { "Checking...", new[] { "检查中…", "Vérification…", "確認中…", "Verificando…", "Проверка…", "Comprobando…" } },

            // Settings rail & headers
            { "Display", new[] { "显示", "Affichage", "表示", "Tela", "Экран", "Pantalla" } },
            { "Graphics", new[] { "图形", "Graphismes", "グラフィック", "Gráficos", "Графика", "Gráficos" } },
            { "RT & Upscaling", new[] { "光追与超分", "RT & Upscaling", "RT・アップスケール", "RT e Upscaling", "RT и апскейл", "RT y reescalado" } },
            { "Audio & QoL", new[] { "音频与体验", "Audio & QoL", "音声・快適化", "Áudio e QoL", "Звук и QoL", "Audio y QoL" } },
            { "QUICK PRESETS", new[] { "画质预设", "PRÉRÉGLAGES", "プリセット", "PREDEFINIÇÕES", "БЫСТРЫЕ ПРЕСЕТЫ", "PREAJUSTES" } },
            { "PS2 Authentic", new[] { "PS2 原汁原味", "PS2 Authentique", "PS2オリジナル", "PS2 Autêntico", "PS2 Оригинал", "PS2 Auténtico" } },
            { "HD Classic", new[] { "高清经典", "HD Classique", "HDクラシック", "HD Clássico", "HD Классика", "HD Clásico" } },
            { "Handheld", new[] { "掌机", "Portable", "携帯機", "Portátil", "Портатив", "Portátil" } },
            { "Reset to Defaults", new[] { "恢复默认", "Réinitialiser", "初期設定に戻す", "Restaurar padrões", "Сбросить настройки", "Restablecer" } },
            { "Cancel", new[] { "取消", "Annuler", "キャンセル", "Cancelar", "Отмена", "Cancelar" } },
            { "Save", new[] { "保存", "Enregistrer", "保存", "Salvar", "Сохранить", "Guardar" } },
            { "Close", new[] { "关闭", "Fermer", "閉じる", "Fechar", "Закрыть", "Cerrar" } },

            // Section titles
            { "OUTPUT & WINDOW", new[] { "输出与窗口", "SORTIE & FENÊTRE", "出力・ウィンドウ", "SAÍDA E JANELA", "ВЫВОД И ОКНО", "SALIDA Y VENTANA" } },
            { "FRAME PACING", new[] { "帧率与同步", "SYNCHRONISATION", "フレーム制御", "TAXA DE QUADROS", "КАДРЫ И СИНХРОНИЗАЦИЯ", "VELOCIDAD Y SINCRONÍA" } },
            { "RESOLUTION & AA", new[] { "分辨率与抗锯齿", "RÉSOLUTION & AA", "解像度・AA", "RESOLUÇÃO E AA", "РАЗРЕШЕНИЕ И СГЛАЖИВАНИЕ", "RESOLUCIÓN Y AA" } },
            { "TEXTURES & ART STYLE", new[] { "纹理与画面风格", "TEXTURES & STYLE", "テクスチャ・表現", "TEXTURAS E ESTILO", "ТЕКСТУРЫ И СТИЛЬ", "TEXTURAS Y ESTILO" } },
            { "WORLD & VISIBILITY", new[] { "视距与场景", "MONDE & VISIBILITÉ", "描画距離・視界", "MUNDO E VISIBILIDADE", "МИР И ДАЛЬНОСТЬ", "MUNDO Y VISIBILIDAD" } },
            { "RAY TRACING", new[] { "光线追踪", "RAY TRACING", "レイトレーシング", "RAY TRACING", "ТРАССИРОВКА ЛУЧЕЙ", "TRAZADO DE RAYOS" } },
            { "TEMPORAL UPSCALING & FG", new[] { "时域超分与帧生成", "UPSCALING & FG", "アップスケール・FG", "UPSCALING E FG", "АПСКЕЙЛИНГ И ГЕНЕРАЦИЯ КАДРОВ", "REESCALADO Y FG" } },
            { "AUDIO", new[] { "音频", "AUDIO", "オーディオ", "ÁUDIO", "АУДИО", "AUDIO" } },
            { "INTERFACE & LANGUAGE", new[] { "界面与语言", "INTERFACE & LANGUE", "UI・言語", "INTERFACE E IDIOMA", "ИНТЕРФЕЙС И ЯЗЫК", "INTERFAZ E IDIOMA" } },

            // Option labels
            { "Renderer", new[] { "渲染器", "Moteur de rendu", "レンダラー", "Renderizador", "Рендерер", "Renderizador" } },
            { "Graphics adapter (GPU)", new[] { "图形处理器 (GPU)", "Carte graphique (GPU)", "グラフィックボード (GPU)", "Adaptador gráfico (GPU)", "Видеокарта (GPU)", "Adaptador gráfico (GPU)" } },
            { "Display mode", new[] { "显示模式", "Mode d'affichage", "表示モード", "Modo de exibição", "Режим экрана", "Modo de pantalla" } },
            { "Aspect ratio", new[] { "画面比例", "Format d'image", "アスペクト比", "Proporção", "Соотношение сторон", "Relación de aspecto" } },
            { "Output filter", new[] { "输出缩放滤镜", "Filtre de sortie", "出力フィルター", "Filtro de saída", "Фильтр вывода", "Filtro de salida" } },
            { "Sharpening", new[] { "画面锐化", "Netteté", "シャープ化", "Nitidez", "Резкость", "Nitidez" } },
            { "Frame rate", new[] { "帧率上限", "Fréquence d'images", "フレームレート", "Taxa de quadros", "Частота кадров", "Fotogramas" } },
            { "VSync", new[] { "垂直同步", "Synchro verticale", "垂直同期", "VSync", "Вертикальная синхр.", "VSync" } },
            { "Dynamic FPS", new[] { "动态帧率解耦", "FPS dynamique", "動的FPS", "FPS dinâmico", "Динамический FPS", "FPS dinámico" } },
            { "Internal resolution", new[] { "内部渲染分辨率", "Résolution interne", "内部解像度", "Resolução interna", "Внутреннее разрешение", "Resolución interna" } },
            { "MSAA", new[] { "多重采样抗锯齿", "MSAA", "MSAA", "MSAA", "MSAA", "MSAA" } },
            { "Post-process AA", new[] { "后处理抗锯齿", "Anticrénelage post", "ポストAA", "AA pós-process.", "Пост-сглаживание", "AA posproceso" } },
            { "Anisotropic filtering", new[] { "各向异性过滤", "Filtrage anisotrope", "異方性フィルタリング", "Filtragem anisotrópica", "Анизотропная фильтрация", "Filtrado anisotrópico" } },
            { "Model outlines", new[] { "角色与模型描边", "Contours des modèles", "モデル輪郭線", "Contornos de modelos", "Контуры моделей", "Contornos de modelos" } },
            { "Sprite filtering", new[] { "2D精灵与立绘过滤", "Filtrage des sprites", "スプライト補間", "Filtro de sprites", "Фильтрация спрайтов", "Filtrado de sprites" } },
            { "Dialog & DoF blur", new[] { "对话与景深模糊", "Flou dialogue & DoF", "会話・被写界深度ぼかし", "Desfoque diálogo/DoF", "Размытие диалогов и DoF", "Desenfoque diálogo/DoF" } },
            { "PS2 anti-blur", new[] { "PS2去隔行模糊", "Anti-flou PS2", "PS2ぼかし除去", "Anti-desfoque PS2", "Анти-размытие PS2", "Antidesenfoque PS2" } },
            { "Draw distance", new[] { "绘制距离", "Distance d'affichage", "描画距離", "Distância de visão", "Дальность прорисовки", "Distancia de dibujado" } },
            { "Distance culling", new[] { "远景雾效裁剪", "Brume de distance", "遠景フォグ", "Neblina de distância", "Туман и отсечение", "Niebla de distancia" } },
            { "Geo RT", new[] { "Geo RT 光线追踪", "Geo RT", "Geo RT レイトレ", "Geo RT", "Geo RT (трассировка)", "Geo RT" } },
            { "RT quality", new[] { "光追画质", "Qualité RT", "RT品質", "Qualidade de RT", "Качество RT", "Calidad de RT" } },
            { "RT denoiser", new[] { "光追降噪器", "Débruiteur RT", "RTデノイザー", "Redutor de ruído RT", "Шумоподавление RT", "Reductor de ruido RT" } },
            { "DLSS RR preset", new[] { "DLSS RR 模型预设", "Modèle DLSS RR", "DLSS RR プリセット", "Modelo DLSS RR", "Пресет DLSS RR", "Modelo DLSS RR" } },
            { "Upscaler", new[] { "超分辨率技术", "Mise à l'échelle", "アップスケーラー", "Upscaler", "Апскейлер", "Reescalador" } },
            { "Upscaler quality", new[] { "超分辨率画质", "Qualité d'upscaling", "アップスケール品質", "Qualidade do upscaler", "Качество апскейлера", "Calidad de reescalado" } },
            { "DLSS SR preset", new[] { "DLSS SR 模型预设", "Modèle DLSS SR", "DLSS SR プリセット", "Modelo DLSS SR", "Пресет DLSS SR", "Modelo DLSS SR" } },
            { "Frame generation", new[] { "帧生成", "Génération d'images", "フレーム生成", "Geração de quadros", "Генерация кадров", "Generación de cuadros" } },
            { "Master volume", new[] { "主音量", "Volume principal", "マスター音量", "Volume principal", "Общая громкость", "Volumen general" } },
            { "Mute audio (M)", new[] { "静音 (M)", "Muet (M)", "ミュート (M)", "Mudo (M)", "Выключить звук (M)", "Silenciar (M)" } },
            { "Audio interpolation", new[] { "音频重采样插值", "Interpolation audio", "音声補間", "Interpolação de áudio", "Интерполяция звука", "Interpolación de audio" } },
            { "Language", new[] { "界面语言", "Langue", "言語", "Idioma", "Язык", "Idioma" } },
            { "Theme", new[] { "界面主题", "Thème", "テーマ", "Tema", "Тема оформления", "Tema" } },
            { "Performance overlay (F3)", new[] { "性能监视器 (F3)", "Compteur perf (F3)", "パフォーマンス表示 (F3)", "Monitor de FPS (F3)", "Монитор FPS (F3)", "Monitor de FPS (F3)" } },
            { "Button prompts", new[] { "按键提示风格", "Icônes de boutons", "ボタン表記", "Ícones dos botões", "Подсказки кнопок", "Iconos de botones" } },
            { "Hide gameplay HUD (F2)", new[] { "隐藏游戏HUD (F2)", "Masquer le HUD (F2)", "HUD非表示 (F2)", "Ocultar HUD (F2)", "Скрыть HUD (F2)", "Ocultar HUD (F2)" } },
            { "Skip intro", new[] { "跳过开场画面", "Passer l'intro", "イントロスキップ", "Pular intro", "Пропуск заставки", "Saltar intro" } },
            { "Auto-load savestate", new[] { "启动自动读档", "Chargement auto", "起動時ステート読込", "Carregar estado ao iniciar", "Автозагрузка слота", "Cargar estado al iniciar" } },
            { "Hide launcher window while playing", new[] { "游戏运行时隐藏启动器窗口", "Masquer le lanceur pendant le jeu", "プレイ中はランチャーを隠す", "Ocultar inicializador durante o jogo", "Скрывать лаунчер во время игры", "Ocultar lanzador al jugar" } },
            { "EE cycle scale", new[] { "EE 周期倍率", "Échelle de cycles EE", "EEサイクル倍率", "Escala de ciclos EE", "Масштаб циклов EE", "Escala de ciclos EE" } },
            { "Force point sampling", new[] { "强制最近邻采样", "Forcer l'échantillonnage point", "強制ポイントサンプリング", "Forçar amostragem por ponto", "Принуд. точечная фильтрация", "Forzar muestreo por punto" } },
            { "Draw statistics", new[] { "绘制调用统计", "Statistiques de rendu", "描画統計ログ", "Estatísticas de desenho", "Статистика отрисовки", "Estadísticas de dibujado" } },
            { "Dialog trace", new[] { "对话与镜头追踪日志", "Trace dialogues & caméra", "会話・カメラトレース", "Rastreamento de diálogos", "Трассировка диалогов", "Traza de diálogos" } },

            // Data & Saves
            { "GAME INSTALLATION", new[] { "游戏数据安装", "INSTALLATION DU JEU", "ゲームインストール", "INSTALAÇÃO DO JOGO", "УСТАНОВКА ИГРЫ", "INSTALACIÓN DEL JUEGO" } },
            { "Install or switch between Shining Force EXA USA (NTSC-U / Undub) and Japan (NTSC-J). Both regions can be installed side by side without affecting saves.", new[] { "安装或切换美版 (NTSC-U / Undub) 与日版 (NTSC-J)。两个区域可共存，不影响存档。", "Installez ou basculez entre les versions USA (NTSC-U / Undub) et Japon (NTSC-J). Les deux régions coexistent sans toucher aux sauvegardes.", "北米版 (NTSC-U / Undub) と日本版 (NTSC-J) をインストール・切替できます。両リージョンはセーブデータに影響せず共存可能です。", "Instale ou alterne entre USA (NTSC-U / Undub) e Japão (NTSC-J). Ambas as regiões coexistem sem afetar os saves.", "Установите или переключитесь между версиями США (NTSC-U / Undub) и Японии (NTSC-J). Оба региона могут быть установлены одновременно без риска для сейвов.", "Instala o alterna entre USA (NTSC-U / Undub) y Japón (NTSC-J). Ambas regiones pueden coexistir sin afectar las partidas." } },
            { "Active game region", new[] { "当前游戏区域", "Région active du jeu", "使用するゲームリージョン", "Região ativa do jogo", "Активный регион игры", "Región activa del juego" } },
            { "not installed", new[] { "未安装", "non installé", "未インストール", "não instalado", "не установлен", "no instalado" } },
            { "Installed: NTSC-U & NTSC-J", new[] { "已安装：NTSC-U 与 NTSC-J", "Installés : NTSC-U et NTSC-J", "インストール済：NTSC-U および NTSC-J", "Instalados: NTSC-U e NTSC-J", "Установлены: NTSC-U и NTSC-J", "Instalados: NTSC-U y NTSC-J" } },
            { "Installed: NTSC-U (install a JP disc to add NTSC-J)", new[] { "已安装：NTSC-U（可安装日版光盘以添加 NTSC-J）", "Installé : NTSC-U (installez un disque JP pour ajouter NTSC-J)", "インストール済：NTSC-U（日本版ディスクで NTSC-J を追加可能）", "Instalado: NTSC-U (instale um disco JP para adicionar NTSC-J)", "Установлен: NTSC-U (установите JP-диск, чтобы добавить NTSC-J)", "Instalado: NTSC-U (instala un disco JP para añadir NTSC-J)" } },
            { "Installed: NTSC-J (install a USA disc to add NTSC-U)", new[] { "已安装：NTSC-J（可安装美版光盘以添加 NTSC-U）", "Installé : NTSC-J (installez un disque USA pour ajouter NTSC-U)", "インストール済：NTSC-J（北米版ディスクで NTSC-U を追加可能）", "Instalado: NTSC-J (instale um disco USA para adicionar NTSC-U)", "Установлен: NTSC-J (установите USA-диск, чтобы добавить NTSC-U)", "Instalado: NTSC-J (instala un disco USA para añadir NTSC-U)" } },
            { "No game disc installed yet", new[] { "尚未安装游戏光盘", "Aucun disque de jeu installé", "ゲームディスクは未インストールです", "Nenhum disco instalado ainda", "Диск с игрой ещё не установлен", "Aún no hay ningún disco instalado" } },
            { "Click to switch between NTSC-U (USA) and NTSC-J (Japan)", new[] { "点击切换 NTSC-U（美版）与 NTSC-J（日版）", "Cliquer pour basculer entre NTSC-U (USA) et NTSC-J (Japon)", "クリックして NTSC-U（北米版）と NTSC-J（日本版）を切替", "Clique para alternar entre NTSC-U (USA) e NTSC-J (Japão)", "Нажмите для переключения между NTSC-U (США) и NTSC-J (Япония)", "Haz clic para cambiar entre NTSC-U (USA) y NTSC-J (Japón)" } },
            { "{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept.", new[] { "{0} 已安装。\n\n是否使用所选副本替换游戏文件？您的存档与设置将被保留。", "{0} est déjà installé.\n\nRemplacer les fichiers du disque par la copie sélectionnée ? Vos sauvegardes et paramètres seront conservés.", "{0} は既にインストールされています。\n\n選択したコピーでディスクファイルを置き換えますか？セーブデータと設定は保持されます。", "{0} já está instalado.\n\nSubstituir os arquivos do disco pela cópia selecionada? Seus saves e configurações serão mantidos.", "Версия {0} уже установлена.\n\nЗаменить файлы диска выбранной копией? Ваши сохранения и настройки останутся нетронутыми.", "{0} ya está instalado.\n\n¿Reemplazar los archivos del disco con la copia seleccionada? Tus partidas y ajustes se conservarán." } },
            { "{0} installed successfully.", new[] { "{0} 安装成功。", "{0} installé avec succès.", "{0} のインストールが完了しました。", "{0} instalado com sucesso.", "Версия {0} успешно установлена.", "{0} instalado correctamente." } },
            { "SAVES, MEDIA & CACHE", new[] { "存档、截图与缓存", "SAUVEGARDES & CACHE", "セーブ・画像・キャッシュ", "SAVES, MÍDIA E CACHE", "СОХРАНЕНИЯ, СКРИНШОТЫ И КЭШ", "PARTIDAS, CAPTURAS Y CACHÉ" } },
            { "Install Image (.iso/.chd/.bin/.cue)", new[] { "安装光盘镜像 (.iso/.chd/.bin/.cue)", "Installer une image (.iso/.chd/.bin/.cue)", "ディスクイメージをインストール", "Instalar imagem (.iso/.chd/.bin/.cue)", "Установить образ (.iso/.chd/.bin/.cue)", "Instalar imagen (.iso/.chd/.bin/.cue)" } },
            { "Install Folder", new[] { "安装游戏文件夹", "Installer un dossier", "フォルダからインストール", "Instalar pasta", "Установить из папки", "Instalar carpeta" } },
            { "Import PS2 / PCSX2 Saves", new[] { "导入 PS2 / PCSX2 存档", "Importer saves PS2 / PCSX2", "PS2 / PCSX2 セーブを取り込む", "Importar saves PS2 / PCSX2", "Импорт сейвов PS2 / PCSX2", "Importar partidas PS2 / PCSX2" } },
            { "Open Save Folder", new[] { "打开存档目录", "Dossier des sauvegardes", "セーブフォルダを開く", "Abrir pasta de saves", "Папка сохранений", "Carpeta de partidas" } },
            { "Open Screenshots Folder", new[] { "打开截图目录", "Dossier des captures", "スクリーンショットフォルダ", "Abrir capturas de tela", "Папка скриншотов", "Carpeta de capturas" } },
            { "Clear Shader Cache", new[] { "清除着色器缓存", "Vider le cache shaders", "シェーダーキャッシュ削除", "Limpar cache de shaders", "Очистить кэш шейдеров", "Borrar caché de shaders" } },
            { "Open Logs Folder", new[] { "打开日志目录", "Dossier des journaux", "ログフォルダを開く", "Abrir pasta de logs", "Папка логов", "Carpeta de registros" } },
            { "Run System Check", new[] { "运行系统诊断", "Diagnostic système", "システム診断を実行", "Executar diagnóstico", "Проверка системы", "Ejecutar diagnóstico" } },
            { "Advanced / Developer Environment", new[] { "高级与开发者环境变量", "Avancé / Variables d'environnement", "詳細 / 開発者向け環境変数", "Avançado / Variáveis de ambiente", "Дополнительно / Переменные среды", "Avanzado / Variables de entorno" } },

            // System Check
            { "PRE-LAUNCH DIAGNOSTICS", new[] { "启动前硬件诊断", "DIAGNOSTIC MATÉRIEL", "起動前システム診断", "DIAGNÓSTICO DO SISTEMA", "ДИАГНОСТИКА СИСТЕМЫ", "DIAGNÓSTICO DEL SISTEMA" } },
            { "System Compatibility Check", new[] { "系统兼容性检测", "Vérification de compatibilité", "システム互換性チェック", "Verificação de compatibilidade", "Проверка совместимости системы", "Comprobación de compatibilidad" } },
            { "SYSTEM & CPU", new[] { "系统与处理器", "SYSTÈME & CPU", "システム・CPU", "SISTEMA E CPU", "СИСТЕМА И ПРОЦЕССОР", "SISTEMA Y CPU" } },
            { "ACTIVE VULKAN GPU", new[] { "当前 Vulkan 显卡", "GPU VULKAN ACTIF", "アクティブ Vulkan GPU", "GPU VULKAN ATIVA", "АКТИВНАЯ ВИДЕОКАРТА VULKAN", "GPU VULKAN ACTIVA" } },
            { "RENDERERS", new[] { "渲染器支持", "MOTEURS DE RENDU", "レンダラー対応", "RENDERIZADORES", "РЕНДЕРЕРЫ", "RENDERIZADORES" } },
            { "GEO RT, UPSCALING & FG", new[] { "光追、超分与帧生成", "GEO RT, UPSCALING & FG", "GEO RT・超解像・FG", "GEO RT, UPSCALING E FG", "GEO RT, АПСКЕЙЛИНГ И FG", "GEO RT, REESCALADO Y FG" } },
            { "Copy Full Report", new[] { "复制完整报告", "Copier le rapport", "レポートをコピー", "Copiar relatório", "Скопировать отчёт", "Copiar informe" } },
            { "Copied!", new[] { "已复制!", "Copié !", "コピーしました", "Copiado!", "Скопировано!", "¡Copiado!" } },
            { "Re-run Check", new[] { "重新检测", "Relancer", "再チェック", "Verificar novamente", "Повторить", "Reintentar" } },

            // Common values
            { "Auto (System)", new[] { "自动 (系统)", "Auto (Système)", "自動 (システム)", "Auto (Sistema)", "Авто (система)", "Auto (Sistema)" } },
            { "Auto (Detect)", new[] { "自动识别", "Auto (Détecter)", "自動判別", "Auto (Detectar)", "Автоопределение", "Auto (Detectar)" } },
            { "Off", new[] { "关", "Désactivé", "オフ", "Desligado", "Выкл", "Desactivado" } },
            { "On", new[] { "开", "Activé", "オン", "Ligado", "Вкл", "Activado" } },
            { "Auto (Recommended)", new[] { "自动（推荐）", "Auto (Recommandé)", "自動（推奨）", "Auto (Recomendado)", "Авто (рекомендуется)", "Auto (Recomendado)" } },
            { "Windowed", new[] { "窗口化", "Fenêtré", "ウィンドウ", "Janela", "В окне", "Ventana" } },
            { "Fullscreen", new[] { "无边框全屏", "Plein écran", "フルスクリーン", "Tela cheia", "На весь экран", "Pantalla completa" } },
            { "Sharp", new[] { "锐利", "Net", "シャープ", "Nítido", "Чёткий", "Nítido" } },
            { "Smooth", new[] { "平滑", "Lisse", "滑らか", "Suave", "Плавный", "Suave" } },
            { "Lanczos (AR)", new[] { "Lanczos (抗振铃)", "Lanczos (AR)", "Lanczos (AR)", "Lanczos (AR)", "Lanczos (AR)", "Lanczos (AR)" } },
            { "FSR 1.0 (EASU)", new[] { "FSR 1.0 (EASU)", "FSR 1.0 (EASU)", "FSR 1.0 (EASU)", "FSR 1.0 (EASU)", "FSR 1.0 (EASU)", "FSR 1.0 (EASU)" } },
            { "Mailbox (fast)", new[] { "Mailbox (低延迟)", "Mailbox (rapide)", "Mailbox (低遅延)", "Mailbox (rápido)", "Mailbox (быстрый)", "Mailbox (rápido)" } },
            { "Off (timer / VRR)", new[] { "关 (定时 / VRR)", "Désactivé (VRR)", "オフ (タイマー / VRR)", "Desligado (VRR)", "Выкл (таймер / VRR)", "Desactivado (VRR)" } },
            { "Match Hz", new[] { "匹配刷新率", "Fréq. écran", "画面Hz一致", "Igualar Hz", "Частота экрана", "Igualar Hz" } },
            { "Auto (>60)", new[] { "自动 (>60)", "Auto (>60)", "自動 (>60)", "Auto (>60)", "Авто (>60)", "Auto (>60)" } },
            { "Auto (FG)", new[] { "自动 (FG)", "Auto (FG)", "自動 (FG)", "Auto (FG)", "Авто (FG)", "Auto (FG)" } },
            { "Native AA / DLAA (1.0x)", new[] { "原生抗锯齿 / DLAA (1.0x)", "AA Natif / DLAA (1.0x)", "ネイティブAA / DLAA (1.0x)", "AA Nativo / DLAA (1.0x)", "Нативный AA / DLAA (1.0x)", "AA Nativo / DLAA (1.0x)" } },
            { "Normal", new[] { "标准", "Normale", "標準", "Normal", "Обычное", "Normal" } },
            { "High", new[] { "高", "Élevée", "高", "Alta", "Высокое", "Alta" } },
            { "RT Normal", new[] { "RT 标准", "RT Normal", "RT 標準", "RT Normal", "RT Обычное", "RT Normal" } },
            { "RT High", new[] { "RT 高", "RT Élevé", "RT 高", "RT Alto", "RT Высокое", "RT Alto" } },
            { "Quality (0.67x)", new[] { "质量 (0.67x)", "Qualité (0.67x)", "クオリティ (0.67x)", "Qualidade (0.67x)", "Качество (0.67x)", "Calidad (0.67x)" } },
            { "Balanced (0.58x)", new[] { "平衡 (0.58x)", "Équilibré (0.58x)", "バランス (0.58x)", "Equilibrado (0.58x)", "Баланс (0.58x)", "Equilibrado (0.58x)" } },
            { "Performance (0.50x)", new[] { "性能 (0.50x)", "Performance (0.50x)", "パフォーマンス (0.50x)", "Desempenho (0.50x)", "Производительность (0.50x)", "Rendimiento (0.50x)" } },
            { "Ultra Performance (0.33x)", new[] { "超级性能 (0.33x)", "Ultra Performance (0.33x)", "ウルトラ性能 (0.33x)", "Ultra Desempenho (0.33x)", "Ультра-производ. (0.33x)", "Ultra Rendimiento (0.33x)" } },
            { "Off (Sharp)", new[] { "关（锐利）", "Désactivé (Net)", "オフ（シャープ）", "Desligado (Nítido)", "Выкл (чёткий)", "Desactivado (Nítido)" } },
            { "On (Bilinear)", new[] { "开（双线性）", "Activé (Bilinéaire)", "オン（バイリニア）", "Ligado (Bilinear)", "Вкл (билинейный)", "Activado (Bilineal)" } },
            { "Thin (HD)", new[] { "细线条 (HD)", "Fin (HD)", "細め (HD)", "Fino (HD)", "Тонкие (HD)", "Fino (HD)" } },
            { "Original (PS2)", new[] { "原版 (PS2)", "Original (PS2)", "オリジナル (PS2)", "Original (PS2)", "Оригинал (PS2)", "Original (PS2)" } },
            { "Match draw dist.", new[] { "随视距调整", "Selon distance", "描画距離に連動", "Seguir distância", "По дальности", "Según distancia" } },
            { "Light haze", new[] { "轻度雾效", "Brume légère", "軽め", "Neblina leve", "Лёгкая дымка", "Niebla suave" } },
            { "Auto", new[] { "自动", "Auto", "自動", "Auto", "Авто", "Auto" } },
            { "Light", new[] { "浅色", "Clair", "ライト", "Claro", "Светлая", "Claro" } },
            { "Dark", new[] { "深色", "Sombre", "ダーク", "Escuro", "Тёмная", "Oscuro" } },
            { "Compact", new[] { "紧凑卡片", "Compact", "コンパクト", "Compacto", "Компактный", "Compacto" } },
            { "Top Bar", new[] { "顶部状态条", "Barre haute", "トップバー", "Barra superior", "Верхняя панель", "Barra superior" } },
            { "Detailed", new[] { "详细图表", "Détaillé", "詳細グラフ", "Detalhado", "Подробный", "Detallado" } },
            { "Logos only", new[] { "仅跳过标志", "Logos uniquement", "ロゴのみ", "Apenas logos", "Только логотипы", "Solo logos" } },
            { "Intro movie only", new[] { "仅跳过开场动画", "Cinématique uniquement", "OPムービーのみ", "Apenas vídeo inicial", "Только ролик", "Solo video inicial" } },
            { "Logos & intro", new[] { "标志与动画", "Logos & intro", "ロゴ＋OP", "Logos e vídeo", "Логотипы и ролик", "Logos y video" } },

            // Option descriptions
            { "Native Vulkan Geo renderer or software-accurate paraLLEl-GS.", new[] { "原生 Vulkan Geo 渲染器或高精度软件级 paraLLEl-GS。", "Moteur Vulkan Geo natif ou paraLLEl-GS fidèle au matériel.", "ネイティブVulkan Geoまたは高精度なparaLLEl-GS。", "Renderizador Vulkan Geo nativo ou paraLLEl-GS preciso.", "Нативный Vulkan Geo-рендерер или точный paraLLEl-GS.", "Renderizador Vulkan Geo nativo o paraLLEl-GS preciso." } },
            { "Choose which Vulkan GPU runs Geo renderer and paraLLEl-GS.", new[] { "选择用于运行 Geo 渲染器与 paraLLEl-GS 的 Vulkan 显卡。", "Choisit le GPU Vulkan utilisé par Geo et paraLLEl-GS.", "GeoとparaLLEl-GSで使用するVulkan GPUを選択します。", "Escolha qual GPU Vulkan executa o Geo e o paraLLEl-GS.", "Выбор видеокарты Vulkan для Geo-рендерера и paraLLEl-GS.", "Elige qué GPU Vulkan ejecuta Geo y paraLLEl-GS." } },
            { "Borderless fullscreen or resizable desktop window.", new[] { "无边框全屏或可自由调整大小的桌面窗口。", "Plein écran sans bordure ou fenêtre redimensionnable.", "ボーダーレス全画面またはリサイズ可能なウィンドウ。", "Tela cheia sem bordas ou janela redimensionável.", "Полноэкранный режим без рамки или изменяемое окно.", "Pantalla completa sin bordes o ventana redimensionable." } },
            { "Native widescreen & ultrawide camera expansion (no stretching).", new[] { "原生宽屏与超宽屏视野扩展（无画面拉伸）。", "Extension native grand écran et ultra-large (sans étirement).", "引き伸ばしなしのネイティブワイド・ウルトラワイド拡張。", "Expansão nativa widescreen e ultrawide sem distorção.", "Нативное расширение камеры под широкий и ультраширокий экран.", "Expansión nativa panorámica y ultrapanorámica sin deformación." } },
            { "Output scaling filter: Sharp (nearest), Smooth (area), Anti-Ringing Lanczos, or FSR 1.0 EASU.", new[] { "输出缩放滤镜：锐利（最近邻）、平滑（区域）、抗振铃 Lanczos 或 FSR 1.0 EASU。", "Filtre de mise à l'échelle : Net (pixels), Lisse (zone), Lanczos (AR) ou FSR 1.0 EASU.", "出力スケーリング：シャープ（最近傍）、滑らか（エリア）、Lanczos (AR)、またはFSR 1.0 EASU。", "Filtro de escala de saída: Nítido, Suave (área), Lanczos (AR) ou FSR 1.0 EASU.", "Фильтр масштабирования вывода: Чёткий, Плавный (Area), Lanczos (AR) или FSR 1.0 EASU.", "Filtro de escalado de salida: Nítido, Suave (área), Lanczos (AR) o FSR 1.0 EASU." } },
            { "Adaptive Hybrid RCAS contrast sharpening without outline halos or noise amplification.", new[] { "自适应混合 RCAS 对比度锐化，不产生描边光晕且不放大噪点。", "Netteté adaptative Hybrid RCAS sans halos sur les contours ni amplification du bruit.", "輪郭のハローやノイズ増幅を抑えた適応型ハイブリッドRCASシャープ化。", "Nitidez adaptativa Hybrid RCAS sem halos em contornos nem amplificação de ruído.", "Адаптивная резкость Hybrid RCAS без ореолов на контурах и усиления шума.", "Nitidez adaptativa Hybrid RCAS sin halos en contornos ni amplificación de ruido." } },
            { "30 FPS original, native 60 FPS, or >60 FPS 3D interpolation (Geo renderer).", new[] { "30 FPS 原版、原生 60 FPS，或高于 60 FPS 的 3D 插值（Geo 渲染器）。", "30 FPS original, 60 FPS natif ou interpolation 3D >60 FPS (Geo).", "原版30 FPS、ネイティブ60 FPS、または60 FPS超の3D補間。", "30 FPS original, 60 FPS nativo ou interpolação 3D >60 FPS.", "Оригинальные 30 FPS, нативные 60 FPS или 3D-интерполяция выше 60 FPS.", "30 FPS original, 60 FPS nativo o interpolación 3D >60 FPS." } },
            { "FIFO sync, low-latency Mailbox (no tearing), or Off (timer / VRR).", new[] { "FIFO 垂直同步、低延迟 Mailbox（无撕裂）或关闭（VRR）。", "Synchro FIFO, Mailbox faible latence ou désactivée (VRR).", "FIFO同期、低遅延Mailbox、またはオフ（VRR向け）。", "FIFO, Mailbox de baixa latência ou desligado (VRR).", "FIFO, низколатентный Mailbox (без разрывов) или Выкл (VRR).", "FIFO, Mailbox de baja latencia o desactivado (VRR)." } },
            { "Decouples 60 Hz game logic from GPU frame rate to prevent slow-motion below 60 FPS.", new[] { "将 60 Hz 游戏逻辑与 GPU 帧率解耦，防止低于 60 FPS 时变慢。", "Découple la logique 60 Hz du GPU pour éviter les ralentissements.", "60 HzのゲームロジックとGPU描画を分離しスロー化を防ぎます。", "Desacopla a lógica de 60 Hz da GPU para evitar câmera lenta.", "Отвязывает 60 Гц логику от частоты GPU, убирая замедление ниже 60 FPS.", "Desacopla la lógica de 60 Hz de la GPU para evitar cámara lenta." } },
            { "3D render target scale multiplier (Geo renderer).", new[] { "3D 渲染目标倍率（Geo 渲染器）。", "Multiplicateur de résolution interne 3D (Geo).", "3Dレンダーターゲット解像度倍率（Geo）。", "Multiplicador da resolução interna 3D (Geo).", "Множитель внутреннего 3D-разрешения (Geo-рендерер).", "Multiplicador de resolución interna 3D (Geo)." } },
            { "Hardware multisampling (available up to 4x resolution when RT/Upscaler/FG are off).", new[] { "硬件多重采样抗锯齿（未开启光追/超分/帧生成时最高支持 4x）。", "Multi-échantillonnage matériel (jusqu'à 4x sans RT/Upscaler/FG).", "ハードウェアMSAA（RT/超解像/FGオフ時、4xまで）。", "Multiamostragem por hardware (até 4x sem RT/Upscaler/FG).", "Аппаратное сглаживание MSAA (до 4x при выключенных RT/апскейле/FG).", "Multimuestreo por hardware (hasta 4x sin RT/reescalado/FG)." } },
            { "Post-process edge anti-aliasing pass.", new[] { "后处理边缘抗锯齿通道。", "Passe d'anticrénelage en post-traitement.", "ポストプロセスによるエッジAA。", "Antisserrilhamento de pós-processamento.", "Пост-обработка краёв (FXAA / SMAA).", "Antialiasing de posproceso (FXAA / SMAA)." } },
            { "Improves 3D texture sharpness at oblique angles.", new[] { "提升斜视角下 3D 纹理的清晰度。", "Améliore la netteté des textures 3D en angle rasant.", "斜めから見た3Dテクスチャの鮮明度を向上させます。", "Melhora a nitidez de texturas 3D em ângulos inclinados.", "Повышает чёткость 3D-текстур под острыми углами.", "Mejora la nitidez de texturas 3D en ángulos oblicuos." } },
            { "Black cel-shading contour around characters and 3D objects.", new[] { "角色与 3D 物体周围的黑色卡通描边轮廓。", "Contour noir cel-shading autour des personnages et objets 3D.", "キャラクターや3Dオブジェクトの黒い輪郭線。", "Contorno cel-shading ao redor de personagens e objetos 3D.", "Чёрный cel-shading контур вокруг персонажей и 3D-объектов.", "Contorno negro cel-shading en personajes y objetos 3D." } },
            { "Sharp unfiltered (Off) or bilinear (On) for portraits, HUD & 2D sprites.", new[] { "立绘、HUD 与 2D 精灵的锐利像素（关）或双线性平滑（开）。", "Filtrage net (Désactivé) ou bilinéaire (Activé) pour portraits et HUD.", "立ち絵・HUD・2D要素のドット表示または補間。", "Nítido (Desligado) ou bilinear (Ligado) para retratos e HUD.", "Чёткие пиксели (Выкл) или билинейное сглаживание (Вкл) для 2D и портретов.", "Nítido (Desactivado) o bilineal (Activado) para retratos y HUD." } },
            { "Matches native 1x blur softness for dialog backgrounds and depth-of-field at high resolutions.", new[] { "在高分辨率下保持原版 1x 的对话背景与景深柔和模糊效果。", "Conserve la douceur du flou d'origine pour les dialogues et DoF.", "高解像度でも会話背景や被写界深度の元のぼかしを再現します。", "Mantém a suavidade original do desfoque de diálogos e DoF.", "Сохраняет мягкость оригинального размытия диалогов и глубины резкости.", "Conserva la suavidad original del desenfoque de diálogos y DoF." } },
            { "Removes PS2 interlace / half-pixel anti-flicker softening.", new[] { "去除 PS2 隔行扫描与防闪烁造成的画面柔化。", "Supprime le flou anti-scintillement d'entrelacement PS2.", "PS2のインターレース・ちらつき防止ぼかしを除去します。", "Remove o desfoque anti-cintilação de entrelaçamento do PS2.", "Убирает PS2-размытие анти-мерцания и чересстрочную мягкость.", "Elimina el suavizado antiparpadeo entrelazado de PS2." } },
            { "Extends character & object visibility without changing AI or aggro.", new[] { "扩大角色与物体可视距离，不影响 AI 或仇恨范围。", "Étend la visibilité des personnages et décors sans modifier l'IA.", "AIや索敵範囲を変えずに描画距離を拡張します。", "Aumenta a distância de visão sem alterar a IA.", "Увеличивает дальность видимости персонажей и объектов без изменения ИИ.", "Amplía la visibilidad de personajes y objetos sin alterar la IA." } },
            { "Adjusts how far and how strongly distant scenery fades into background haze.", new[] { "调整远处景物融入背景雾效的距离与强度。", "Règle la distance et l'intensité de la brume sur les décors lointains.", "遠景が背景フォグに溶け込む距離と強さを調整します。", "Ajusta a distância e intensidade da neblina nos cenários distantes.", "Настраивает дальность и плотность дымки на далёких объектах.", "Ajusta la distancia e intensidad de la niebla en el horizonte." } },
            { "Real-time hardware ray-traced soft shadows, reflections & GI (requires RT GPU).", new[] { "实时硬件光线追踪软阴影、反射与全局光照（需要支持光追的显卡）。", "Ombres douces, reflets et GI par ray tracing matériel en temps réel.", "リアルタイムハードウェアRTによるソフトシャドウ・反射・GI。", "Sombras suaves, reflexos e GI por ray tracing em tempo real.", "Аппаратная трассировка лучей: мягкие тени, отражения и GI.", "Sombras suaves, reflejos e iluminación global por ray tracing." } },
            { "Normal: soft shadows, reflections, GI & refraction. High: adds deep RTAO, RT-lit reflections & volumetric lighting.", new[] { "标准：软阴影、反射、全局光照与折射。高：新增深度 RTAO、光追反射光照与体积光。", "Normale : ombres douces, reflets, GI et réfraction. Élevée : ajoute RTAO profond, reflets éclairés par RT et éclairage volumétrique.", "標準：ソフトシャドウ・反射・GI・屈折。高：高精細RTAO・RTライティング反射・ボリューメトリックライトを追加。", "Normal: sombras suaves, reflexos, GI e refração. Alta: adiciona RTAO profundo, reflexos iluminados por RT e iluminação volumétrica.", "Обычное: мягкие тени, отражения, GI и преломление. Высокое: глубокий RTAO, RT-освещение в отражениях и объёмный свет.", "Normal: sombras suaves, reflejos, GI y refracción. Alta: añade RTAO profundo, reflejos iluminados por RT e iluminación volumétrica." } },
            { "Cross-vendor ReBLUR, NVIDIA DLSS Ray Reconstruction, or fast SVGF.", new[] { "跨厂商 ReBLUR、NVIDIA DLSS 光线重建或高速 SVGF。", "ReBLUR universel, NVIDIA DLSS Ray Reconstruction ou SVGF rapide.", "汎用ReBLUR、NVIDIA DLSS RR、または軽量SVGF。", "ReBLUR universal, NVIDIA DLSS Ray Reconstruction ou SVGF rápido.", "Универсальный ReBLUR, NVIDIA DLSS Ray Reconstruction или быстрый SVGF.", "ReBLUR universal, NVIDIA DLSS Ray Reconstruction o SVGF rápido." } },
            { "Ray Reconstruction Transformer preset: D / E (DLSS 4.0) or F (DLSS 4.5).", new[] { "光线重建 Transformer 模型预设：D / E（DLSS 4.0）或 F（DLSS 4.5）。", "Modèle Transformer Ray Reconstruction : D / E (DLSS 4.0) ou F (DLSS 4.5).", "レイ再構成Transformerモデル：D / E (DLSS 4.0) または F (DLSS 4.5)。", "Modelo Transformer Ray Reconstruction: D / E (DLSS 4.0) ou F (DLSS 4.5).", "Пресет трансформера Ray Reconstruction: D / E (DLSS 4.0) или F (DLSS 4.5).", "Modelo Transformer Ray Reconstruction: D / E (DLSS 4.0) o F (DLSS 4.5)." } },
            { "Temporal upscaling for Geo renderer & Geo RT: AMD FSR 3.1/4 or NVIDIA DLSS 3/4/4.5.", new[] { "Geo 渲染器与光追时域超分：AMD FSR 3.1/4 或 NVIDIA DLSS 3/4/4.5。", "Upscaling temporel pour Geo & Geo RT : AMD FSR 3.1/4 ou NVIDIA DLSS 3/4/4.5.", "Geo・Geo RT向け時系列超解像：AMD FSR 3.1/4 または NVIDIA DLSS 3/4/4.5。", "Upscaling temporal para Geo e Geo RT: AMD FSR 3.1/4 ou NVIDIA DLSS 3/4/4.5.", "Временной апскейлинг для Geo и Geo RT: AMD FSR 3.1/4 или NVIDIA DLSS 3/4/4.5.", "Reescalado temporal para Geo y Geo RT: AMD FSR 3.1/4 o NVIDIA DLSS 3/4/4.5." } },
            { "Internal render scale for FSR / DLSS (from Native AA / DLAA to Ultra Performance).", new[] { "FSR / DLSS 内部渲染比例（从原生 AA / DLAA 到超级性能）。", "Échelle interne FSR / DLSS (de AA Natif / DLAA à Ultra Performance).", "FSR / DLSS の内部描画倍率（ネイティブAA / DLAA〜ウルトラ性能）。", "Escala interna do FSR / DLSS (de AA Nativo / DLAA até Ultra Desempenho).", "Внутренний масштаб рендера FSR / DLSS (от Native AA / DLAA до Ультра).", "Escala interna de FSR / DLSS (de AA Nativo / DLAA a Ultra Rendimiento)." } },
            { "DLSS Transformer (K/L/M/J) or fast DLSS 3 CNN (E/F, recommended for RTX 20/30).", new[] { "DLSS Transformer (K/L/M/J) 或高速 DLSS 3 CNN (E/F，推荐 RTX 20/30)。", "DLSS Transformer (K/L/M/J) ou DLSS 3 CNN rapide (E/F, recommandé RTX 20/30).", "DLSS Transformer (K/L/M/J) または高速DLSS 3 CNN (E/F、RTX 20/30推奨)。", "DLSS Transformer (K/L/M/J) ou DLSS 3 CNN rápido (E/F, recomendado RTX 20/30).", "DLSS Transformer (K/L/M/J) или быстрый DLSS 3 CNN (E/F, рекомендуется для RTX 20/30).", "DLSS Transformer (K/L/M/J) o DLSS 3 CNN rápido (E/F, recomendado RTX 20/30)." } },
            { "NVIDIA DLSS Frame Generation (2x on RTX 40+, MFG 3x/4x on RTX 50+).", new[] { "NVIDIA DLSS 帧生成（RTX 40+ 支持 2x，RTX 50+ 支持多帧 3x/4x）。", "NVIDIA DLSS Frame Generation (2x sur RTX 40+, MFG 3x/4x sur RTX 50+).", "NVIDIA DLSSフレーム生成（RTX 40+で2x、RTX 50+でMFG 3x/4x）。", "NVIDIA DLSS Geração de quadros (2x na RTX 40+, MFG 3x/4x na RTX 50+).", "Генерация кадров NVIDIA DLSS (2x на RTX 40+, MFG 3x/4x на RTX 50+).", "Generación de cuadros NVIDIA DLSS (2x en RTX 40+, MFG 3x/4x en RTX 50+)." } },
            { "Requires NVIDIA RTX 40+ on Windows.", new[] { "需要 Windows 平台与 NVIDIA RTX 40 及以上显卡。", "Requiert une NVIDIA RTX 40+ sous Windows.", "Windows環境およびNVIDIA RTX 40シリーズ以降が必要です。", "Requer NVIDIA RTX 40+ no Windows.", "Требуется NVIDIA RTX 40+ на Windows.", "Requiere NVIDIA RTX 40+ en Windows." } },
            { "Overall game audio output volume (0% to 100%).", new[] { "游戏全局音频输出音量（0% 至 100%）。", "Volume global de la sortie audio du jeu (0% à 100%).", "ゲーム全体の出力音量（0%〜100%）。", "Volume geral de saída de áudio do jogo (0% a 100%).", "Общая громкость звука игры (от 0% до 100%).", "Volumen general de salida de audio del juego (0% a 100%)." } },
            { "Mute all game audio output (in-game shortcut: M).", new[] { "静音所有游戏音频输出（游戏内快捷键：M）。", "Coupe entièrement le son du jeu (raccourci : M).", "ゲームの全音声をミュートします（ゲーム内：M）。", "Silencia todo o áudio do jogo (atalho: M).", "Отключить весь звук в игре (клавиша в игре: M).", "Silencia todo el audio del juego (atajo: M)." } },
            { "SPU2 voice resampling filter: PS2 Gaussian, Cubic Hermite, or 8-tap Windowed Sinc.", new[] { "SPU2 语音重采样滤波：PS2 高斯、三次埃尔米特或 8 阶窗函数 Sinc。", "Filtre de rééchantillonnage SPU2 : Gaussien PS2, Cubique ou Sinc 8 points.", "SPU2音声リサンプリング：PS2ガウス、キュービック、8タップSinc。", "Filtro de reamostragem SPU2: Gaussiano PS2, Cúbico ou Sinc 8-tap.", "Фильтр ресемплинга SPU2: PS2 Гаусс, кубический или 8-точечный Sinc.", "Filtro de remuestreo SPU2: Gaussiano PS2, Cúbico o Sinc de 8 puntos." } },
            { "Interface language for the launcher and in-game menu (Auto detects OS language).", new[] { "启动器与游戏内菜单界面语言（自动检测系统语言）。", "Langue du lanceur et du menu en jeu (Auto détecte le système).", "ランチャーとゲーム内メニューの表示言語（自動はOS言語）。", "Idioma do inicializador e menu no jogo (Auto detecta o sistema).", "Язык лаунчера и внутриигрового меню (Авто определяет язык системы).", "Idioma del lanzador y menú en juego (Auto detecta el sistema)." } },
            { "Interface theme for the launcher and all in-game overlays (Light default, Auto follows OS).", new[] { "启动器与所有游戏内覆盖界面的主题（默认浅色，自动跟随系统）。", "Thème du lanceur et de tous les menus en jeu (Clair par défaut, Auto suit le système).", "ランチャーおよびゲーム内オーバーレイのテーマ（標準はライト、自動はOSに準拠）。", "Tema do inicializador e de todos os menus no jogo (Claro padrão, Auto segue o sistema).", "Тема интерфейса лаунчера и всех ингейм-оверлеев (Светлая по умолчанию, Авто — как в ОС).", "Tema del lanzador y de todos los menús en juego (Claro por defecto, Auto sigue al sistema)." } },
            { "On-screen FPS, frame time and hardware telemetry mode (hotkey: F3).", new[] { "屏幕 FPS、帧时间与硬件监控模式（快捷键：F3）。", "Mode d'affichage FPS, temps d'image et télémétrie (touche F3).", "FPS・フレームタイム・ハードウェア統計の表示モード（F3）。", "Modo de exibição de FPS, tempo de quadro e telemetria (F3).", "Режим отображения FPS, времени кадра и телеметрии (F3).", "Modo de FPS, tiempo de cuadro y telemetría de hardware (F3)." } },
            { "Hide gameplay HUD while keeping dialogs and menus visible (hotkey: F2).", new[] { "隐藏战斗与探索 HUD，保留对话与菜单（快捷键：F2）。", "Masque le HUD en jeu tout en gardant dialogues et menus (F2).", "会話・メニューを維持したままゲームHUDを非表示（F2）。", "Oculta o HUD mantendo diálogos e menus visíveis (F2).", "Скрывает боевой HUD, сохраняя диалоги и меню (F2).", "Oculta el HUD manteniendo diálogos y menús visibles (F2)." } },
            { "Automatically skip boot logos, opening movie, or both on startup.", new[] { "启动时自动跳过品牌标志、开场动画或两者。", "Passe automatiquement les logos et/ou la cinématique d'intro.", "起動時のロゴやOPムービーを自動でスキップします。", "Pula automaticamente os logotipos e/ou o vídeo de abertura.", "Автоматически пропускает логотипы и/или вступительный ролик.", "Salta automáticamente los logos y/o el video de apertura." } },
            { "Gamepad icon style in menu hints (Auto detects PlayStation vs Xbox/Steam Deck).", new[] { "菜单提示中的手柄按键风格（自动识别 PlayStation 或 Xbox / Steam Deck）。", "Style des icônes manette dans les menus (Auto détecte PlayStation / Xbox).", "メニューのボタン表記（自動はPlayStationとXbox/Deckを判別）。", "Estilo de ícones do controle nos menus (Auto detecta PlayStation ou Xbox).", "Стиль иконок геймпада в подсказках (Авто определяет PlayStation / Xbox / Deck).", "Estilo de iconos de mando en los menús (Auto detecta PlayStation o Xbox)." } },
            { "Load a savestate slot immediately on game boot.", new[] { "游戏启动时自动加载指定的即时存档槽位。", "Charge automatiquement un emplacement d'état au démarrage.", "起動時に指定したクイックセーブスロットを自動読み込みします。", "Carrega automaticamente um slot de savestate ao iniciar o jogo.", "Автоматически загружать выбранный слот сейвстейта при запуске игры.", "Carga automáticamente una ranura de estado al iniciar el juego." } },
            { "CPU timing throttle: 0 = unlimited host speed, 1 = native EE.", new[] { "CPU 节奏限制：0 = 不限主机速度，1 = 原生 EE 速率。", "Régulation CPU : 0 = vitesse hôte illimitée, 1 = EE natif.", "CPUタイミング制御：0 = 無制限、1 = ネイティブEE。", "Controle de clock da CPU: 0 = ilimitado, 1 = EE nativo.", "Ограничение тактов CPU: 0 = без лимита, 1 = нативный EE.", "Control de ciclos de CPU: 0 = sin límite, 1 = EE nativo." } },
            { "Force nearest-neighbor sampling on all textures including 3D.", new[] { "强制所有纹理（含 3D）使用最近邻采样。", "Force le filtrage au plus proche sur toutes les textures 3D.", "3Dを含む全テクスチャで最近傍補間を強制します。", "Força filtragem por vizinho mais próximo em todas as texturas 3D.", "Принудительно включить точечную фильтрацию для всех 3D-текстур.", "Fuerza muestreo de vecino más cercano en todas las texturas 3D." } },
            { "Log per-frame draw call statistics to stderr.", new[] { "将每帧绘制调用统计输出至 stderr。", "Journalise les statistiques d'appels de rendu sur stderr.", "フレームごとの描画コール統計をstderrへ出力します。", "Registra estatísticas de chamadas de desenho no stderr.", "Выводить статистику вызовов отрисовки каждого кадра в stderr.", "Registra estadísticas de llamadas de dibujado por cuadro en stderr." } },
            { "Log 60 FPS dialog & camera script trace to stderr.", new[] { "将 60 FPS 对话与镜头脚本追踪日志输出至 stderr。", "Journalise la trace des dialogues et caméras 60 FPS sur stderr.", "60 FPS会話・カメラスクリプトのトレースをstderrへ出力します。", "Registra o rastreamento de diálogos e câmera 60 FPS no stderr.", "Выводить трассировку скриптов диалогов и камеры 60 FPS в stderr.", "Registra la traza de diálogos y cámara a 60 FPS en stderr." } },

            // Modals, Upscaler Downloader, Diagnostics & Hints
            { "Upscaler & Ray Reconstruction Libraries (Official AMD / NVIDIA Releases)", new[] { "超分辨率与光线重建组件（AMD / NVIDIA 官方发布）", "Bibliothèques Upscaling & Ray Reconstruction (AMD / NVIDIA)", "アップスケーラー＆レイ再構成ライブラリ（AMD / NVIDIA 公式）", "Bibliotecas de Upscaling e Ray Reconstruction (AMD / NVIDIA)", "Библиотеки апскейлинга и Ray Reconstruction (официальные релизы AMD / NVIDIA)", "Bibliotecas de reescalado y Ray Reconstruction (AMD / NVIDIA)" } },
            { "Download AMD FSR 3.1/4", new[] { "下载 AMD FSR 3.1/4", "Télécharger AMD FSR 3.1/4", "AMD FSR 3.1/4 をダウンロード", "Baixar AMD FSR 3.1/4", "Скачать AMD FSR 3.1/4", "Descargar AMD FSR 3.1/4" } },
            { "Download NVIDIA DLSS 4/4.5 + RR + FG", new[] { "下载 NVIDIA DLSS 4/4.5 + RR + FG", "Télécharger NVIDIA DLSS 4/4.5 + RR + FG", "NVIDIA DLSS 4/4.5 + RR + FG をダウンロード", "Baixar NVIDIA DLSS 4/4.5 + RR + FG", "Скачать NVIDIA DLSS 4/4.5 + RR + FG", "Descargar NVIDIA DLSS 4/4.5 + RR + FG" } },
            { "Import existing PS2 / PCSX2 saves (with automatic backup), access local folders, clear Vulkan shader cache, or run diagnostics.", new[] { "导入现有 PS2 / PCSX2 存档（自动备份）、打开本地目录、清除 Vulkan 着色器缓存或运行系统诊断。", "Importez vos sauvegardes PS2 / PCSX2 (avec sauvegarde auto), ouvrez les dossiers, videz le cache Vulkan ou lancez le diagnostic.", "既存の PS2 / PCSX2 セーブを取り込み（自動バックアップ付）、フォルダ表示・シェーダーキャッシュ削除・診断を行えます。", "Importe saves PS2 / PCSX2 (com backup automático), abra pastas locais, limpe o cache Vulkan ou execute diagnósticos.", "Импортируйте сохранения PS2 / PCSX2 (с автобэкапом), открывайте локальные папки, очищайте кэш шейдеров Vulkan или запускайте диагностику.", "Importa partidas de PS2 / PCSX2 (con respaldo automático), abre carpetas locales, borra el caché de shaders o ejecuta diagnósticos." } },
            { "CUSTOM ENVIRONMENT VARIABLES (KEY=VALUE, ONE PER LINE)", new[] { "自定义环境变量（每行一条 KEY=VALUE）", "VARIABLES D'ENVIRONNEMENT PERSONNALISÉES (CLÉ=VALEUR, UNE PAR LIGNE)", "カスタム環境変数（1行ごとに KEY=VALUE）", "VARIÁVEIS DE AMBIENTE PERSONALIZADAS (CHAVE=VALOR, UMA POR LINHA)", "ПОЛЬЗОВАТЕЛЬСКИЕ ПЕРЕМЕННЫЕ СРЕДЫ (KEY=VALUE, ПО ОДНОЙ НА СТРОКУ)", "VARIABLES DE ENTORNO PERSONALIZADAS (CLAVE=VALOR, UNA POR LÍNEA)" } },
            { "Internal resolution scales 3D targets; Sprite filtering controls 2D portraits, HUD & sprites.", new[] { "内部渲染分辨率缩放 3D 画面；精灵过滤控制 2D 立绘、HUD 与界面纹理。", "La résolution interne redimensionne la 3D ; le filtrage des sprites contrôle les portraits 2D et le HUD.", "内部解像度は3D描画を拡大し、スプライト補間は2D立ち絵とHUDのフィルタを制御します。", "A resolução interna escala os alvos 3D; o filtro de sprites controla retratos 2D e HUD.", "Внутреннее разрешение масштабирует 3D-рендер; фильтрация спрайтов управляет 2D-портретами и HUD.", "La resolución interna escala el 3D; el filtrado de sprites controla retratos 2D y el HUD." } },
            { "paraLLEl-GS uses safe 4:3–16:9 settings (Geo RT, upscaling, MSAA and ultrawide require Geo renderer).", new[] { "paraLLEl-GS 仅支持 4:3–16:9 安全设置（Geo RT、超分、MSAA 与超宽屏需要 Geo 渲染器）。", "paraLLEl-GS utilise des réglages sûrs 4:3–16:9 (Geo RT, upscaling, MSAA et ultra-large requièrent Geo).", "paraLLEl-GSは4:3〜16:9で動作します（Geo RT・超解像・MSAA・ウルトラワイドにはGeoが必要です）。", "paraLLEl-GS usa ajustes seguros 4:3–16:9 (Geo RT, upscaling, MSAA e ultrawide exigem Geo).", "paraLLEl-GS использует безопасные параметры 4:3–16:9 (Geo RT, апскейл, MSAA и ультраширокий формат требуют Geo-рендерер).", "paraLLEl-GS usa ajustes seguros 4:3–16:9 (Geo RT, reescalado, MSAA y ultrapanorámico requieren Geo)." } },
            { "GAME DATA REQUIRED", new[] { "需要游戏数据", "DONNÉES DU JEU REQUISES", "ゲームデータが必要", "DADOS DO JOGO NECESSÁRIOS", "ТРЕБУЮТСЯ ДАННЫЕ ИГРЫ", "SE REQUIEREN DATOS DEL JUEGO" } },
            { "Install Shining Force EXA", new[] { "安装 Shining Force EXA", "Installer Shining Force EXA", "Shining Force EXA をインストール", "Instalar Shining Force EXA", "Установить Shining Force EXA", "Instalar Shining Force EXA" } },
            { "Select a disc backup image or a folder with extracted disc files. Your original files are never modified.", new[] { "请选择光盘镜像文件或已提取的游戏文件夹。您的原始文件不会被修改。", "Sélectionnez une image disque ou un dossier extrait. Vos fichiers d'origine ne sont jamais modifiés.", "ディスクイメージまたは展開済みフォルダを選択してください。元のファイルは変更されません。", "Selecione uma imagem de disco ou pasta extraída. Seus arquivos originais nunca são modificados.", "Выберите образ диска или папку с распакованными файлами игры. Исходные файлы не изменяются.", "Selecciona una imagen de disco o una carpeta extraída. Tus archivos originales nunca se modifican." } },
            { "Supported: ", new[] { "支持版本：", "Pris en charge : ", "対応バージョン：", "Suportados: ", "Поддерживаются: ", "Compatibles: " } },
            { "Select Disc Image (.iso, .chd, .bin, .cue)", new[] { "选择光盘镜像 (.iso, .chd, .bin, .cue)", "Sélectionner une image disque (.iso, .chd, .bin, .cue)", "ディスクイメージを選択 (.iso, .chd, .bin, .cue)", "Selecionar imagem de disco (.iso, .chd, .bin, .cue)", "Выбрать образ диска (.iso, .chd, .bin, .cue)", "Seleccionar imagen de disco (.iso, .chd, .bin, .cue)" } },
            { "Select Extracted Game Folder", new[] { "选择已提取的游戏文件夹", "Sélectionner un dossier de jeu extrait", "展開済みゲームフォルダを選択", "Selecionar pasta do jogo extraída", "Выбрать папку с файлами игры", "Seleccionar carpeta del juego extraída" } },
            { "SAVE DATA IMPORT", new[] { "导入游戏存档", "IMPORTATION DE SAUVEGARDES", "セーブデータ取込", "IMPORTAR SAVES", "ИМПОРТ СОХРАНЕНИЙ", "IMPORTAR PARTIDAS" } },
            { "Import Shining Force EXA (SLUS-21567 / SLPM-66646) saves from a memory card image (.ps2, .mcd), a save archive (.psu), or a folder memory card. Existing saves are backed up automatically.", new[] { "从记忆卡镜像 (.ps2, .mcd)、存档包 (.psu) 或文件夹记忆卡导入 Shining Force EXA (SLUS-21567 / SLPM-66646) 存档。现有存档会自动备份。", "Importez les sauvegardes Shining Force EXA (SLUS-21567 / SLPM-66646) depuis une carte mémoire (.ps2, .mcd), archive (.psu) ou dossier. Sauvegarde automatique.", "メモリーカードイメージ (.ps2, .mcd)、セーブ (.psu)、フォルダから Shining Force EXA (SLUS-21567 / SLPM-66646) のセーブを取り込みます。既存データは自動バックアップされます。", "Importe saves de Shining Force EXA (SLUS-21567 / SLPM-66646) de um memory card (.ps2, .mcd), arquivo (.psu) ou pasta. Saves atuais têm backup automático.", "Импорт сохранений Shining Force EXA (SLUS-21567 / SLPM-66646) из образа карты памяти (.ps2, .mcd), архива (.psu) или папки. Текущие сейвы автоматически копируются в резерв.", "Importa partidas de Shining Force EXA (SLUS-21567 / SLPM-66646) desde tarjeta de memoria (.ps2, .mcd), archivo (.psu) o carpeta. Respaldo automático." } },
            { "Select Memory Card / Save File (.ps2, .psu, .mcd)", new[] { "选择记忆卡或存档文件 (.ps2, .psu, .mcd)", "Sélectionner carte mémoire / fichier (.ps2, .psu, .mcd)", "メモリーカード / セーブファイルを選択 (.ps2, .psu, .mcd)", "Selecionar memory card / save (.ps2, .psu, .mcd)", "Выбрать карту памяти / файл сейва (.ps2, .psu, .mcd)", "Seleccionar tarjeta / archivo (.ps2, .psu, .mcd)" } },
            { "Select PCSX2 / PS2 Save Folder", new[] { "选择 PCSX2 / PS2 存档文件夹", "Sélectionner dossier de sauvegardes PCSX2 / PS2", "PCSX2 / PS2 セーブフォルダを選択", "Selecionar pasta de saves PCSX2 / PS2", "Выбрать папку сохранений PCSX2 / PS2", "Seleccionar carpeta de partidas PCSX2 / PS2" } },
            { "CHECKING...", new[] { "检测中…", "VÉRIFICATION…", "確認中…", "VERIFICANDO…", "ПРОВЕРКА…", "COMPROBANDO…" } },
            { "COMPATIBLE (OK)", new[] { "完全兼容 (OK)", "COMPATIBLE (OK)", "互換性あり (OK)", "COMPATÍVEL (OK)", "СОВМЕСТИМО (OK)", "COMPATIBLE (OK)" } },
            { "CONDITIONAL (OK)", new[] { "基本兼容 (有提示)", "COMPATIBLE (NOTES)", "条件付き互換 (OK)", "COMPATÍVEL (NOTAS)", "СОВМЕСТИМО (С ЗАМЕЧАНИЯМИ)", "COMPATIBLE (CON NOTAS)" } },
            { "NOT COMPATIBLE", new[] { "不兼容", "NON COMPATIBLE", "非対応", "INCOMPATÍVEL", "НЕ СОВМЕСТИМО", "NO COMPATIBLE" } },
            { "Probing OS, CPU instructions, memory, and Vulkan graphics capabilities...", new[] { "正在检测操作系统、CPU 指令集、内存与 Vulkan 显卡功能…", "Analyse du système, CPU, mémoire et capacités Vulkan…", "OS、CPU命令セット、メモリ、Vulkan機能を診断中…", "Verificando SO, instruções da CPU, memória e recursos Vulkan…", "Проверка ОС, инструкций процессора, памяти и возможностей Vulkan…", "Analizando SO, instrucciones de CPU, memoria y Vulkan…" } },
            { "All system requirements are met. Geo renderer and 60 FPS mode are fully supported.", new[] { "已满足全部系统要求，完整支持 Geo 渲染器与 60 FPS 模式。", "Toutes les exigences sont remplies. Le moteur Geo et le mode 60 FPS sont pris en charge.", "すべての動作要件を満たしています。Geoレンダラーおよび60 FPSモードが利用可能です。", "Todos os requisitos foram atendidos. Renderizador Geo e modo 60 FPS totalmente suportados.", "Все системные требования выполнены. Geo-рендерер и режим 60 FPS полностью поддерживаются.", "Se cumplen todos los requisitos. El renderizador Geo y el modo 60 FPS son totalmente compatibles." } },
            { "Your system can run Project Geo-Fortress with the notes listed below.", new[] { "您的设备可以运行 Project Geo-Fortress，请留意以下提示。", "Votre système peut exécuter Project Geo-Fortress avec les remarques ci-dessous.", "以下の注意点を踏まえた上で Project Geo-Fortress を実行できます。", "Seu sistema pode executar o Project Geo-Fortress com as observações abaixo.", "Ваша система может запустить Project Geo-Fortress с учётом замечаний ниже.", "Tu sistema puede ejecutar Project Geo-Fortress con las notas indicadas abajo." } },
            { "Your system does not meet one or more mandatory requirements. See details below.", new[] { "您的设备未满足一项或多项必需的系统要求，请查看下方详情。", "Votre système ne répond pas à une ou plusieurs exigences obligatoires. Voir ci-dessous.", "必須要件を1つ以上満たしていません。詳細は下記をご確認ください。", "Seu sistema não atende a um ou mais requisitos obrigatórios. Veja os detalhes abaixo.", "Ваша система не отвечает одному или нескольким обязательным требованиям. Подробности ниже.", "Tu sistema no cumple uno o más requisitos obligatorios. Consulta los detalles abajo." } },
            { "Starting game...", new[] { "正在启动游戏…", "Démarrage du jeu…", "ゲームを起動中…", "Iniciando o jogo…", "Запуск игры…", "Iniciando el juego…" } },
            { "Close the game window to return to the launcher.", new[] { "关闭游戏窗口即可返回启动器。", "Fermez la fenêtre du jeu pour revenir au lanceur.", "ゲームウィンドウを閉じるとランチャーに戻ります。", "Feche a janela do jogo para retornar ao inicializador.", "Закройте окно игры, чтобы вернуться в лаунчер.", "Cierra la ventana del juego para volver al lanzador." } },

            // Install, runtime status & option values
            { "Close the game before installing or replacing disc data.", new[] { "请先关闭游戏，再安装或替换光盘数据。", "Fermez le jeu avant d'installer ou de remplacer les données du disque.", "ディスクデータをインストール・置換する前にゲームを終了してください。", "Feche o jogo antes de instalar ou substituir os dados do disco.", "Закройте игру перед установкой или заменой данных диска.", "Cierra el juego antes de instalar o reemplazar los datos del disco." } },
            { "Installation failed", new[] { "安装失败", "Échec de l'installation", "インストール失敗", "Falha na instalação", "Ошибка установки", "Error de instalación" } },
            { "Game is running", new[] { "游戏运行中", "Jeu en cours d'exécution", "ゲーム実行中", "Jogo em execução", "Игра запущена", "Juego en ejecución" } },
            { "Restarting game...", new[] { "正在重启游戏…", "Redémarrage du jeu…", "ゲームを再起動中…", "Reiniciando o jogo…", "Перезапуск игры…", "Reiniciando el juego…" } },
            { "Checking your game files...", new[] { "正在验证游戏文件…", "Vérification des fichiers du jeu…", "ゲームファイルを確認中…", "Verificando arquivos do jogo…", "Проверка файлов игры…", "Comprobando archivos del juego…" } },
            { "Installing data from your game backup. Source files will not be modified.", new[] { "正在从您的备份安装游戏数据，原始文件不会被修改。", "Installation depuis votre sauvegarde. Les fichiers source ne sont pas modifiés.", "バックアップからデータをインストールしています。元のファイルは変更されません。", "Instalando dados do seu backup. Os arquivos originais não serão modificados.", "Установка данных из резервной копии. Исходные файлы не изменяются.", "Instalando datos desde tu copia. Los archivos originales no se modifican." } },
            { "Installing your disc data: {0}%", new[] { "正在安装光盘数据：{0}%", "Installation des données du disque : {0}%", "ディスクデータをインストール中：{0}%", "Instalando dados do disco: {0}%", "Установка данных диска: {0}%", "Instalando datos del disco: {0}%" } },
            { "Installing game data: {0}%", new[] { "正在安装游戏数据：{0}%", "Installation du jeu : {0}%", "ゲームデータをインストール中：{0}%", "Instalando jogo: {0}%", "Установка игры: {0}%", "Instalando juego: {0}%" } },
            { "Update available: {0}  ·  Click to download", new[] { "发现新版本：{0}  ·  点击下载", "Mise à jour disponible : {0}  ·  Cliquer pour télécharger", "アップデート利用可能：{0}  ·  クリックしてダウンロード", "Atualização disponível: {0}  ·  Clique para baixar", "Доступно обновление: {0}  ·  Нажмите для загрузки", "Actualización disponible: {0}  ·  Haz clic para descargar" } },
            { "Installed", new[] { "已安装", "Installé", "インストール済", "Instalado", "Установлено", "Instalado" } },
            { "Not installed", new[] { "未安装", "Non installé", "未インストール", "Não instalado", "Не установлено", "No instalado" } },
            { "Managed by RecompLauncher", new[] { "由 RecompLauncher 管理", "Géré par RecompLauncher", "RecompLauncher 管理", "Gerenciado pelo RecompLauncher", "Управляется RecompLauncher", "Gestionado por RecompLauncher" } },
            { "Geo renderer", new[] { "Geo 渲染器", "Moteur Geo", "Geo レンダラー", "Renderizador Geo", "Geo-рендерер", "Renderizador Geo" } },
            { "21:9 (Ultrawide)", new[] { "21:9（超宽屏）", "21:9 (Ultra-large)", "21:9（ウルトラワイド）", "21:9 (Ultrawide)", "21:9 (Ультраширокий)", "21:9 (Ultrapanorámico)" } },
            { "32:9 (Super Ultrawide)", new[] { "32:9（极宽屏）", "32:9 (Super ultra-large)", "32:9（スーパーウルトラワイド）", "32:9 (Super Ultrawide)", "32:9 (Суперширокий)", "32:9 (Super ultrapanorámico)" } },
            { "0 - Unlimited", new[] { "0 - 无限制", "0 - Illimité", "0 - 無制限", "0 - Ilimitado", "0 - Без лимита", "0 - Sin límite" } },
            { "1 - Native EE", new[] { "1 - 原生 EE", "1 - EE natif", "1 - ネイティブEE", "1 - EE nativo", "1 - Нативный EE", "1 - EE nativo" } },
            { "Slot 1", new[] { "槽位 1", "Slot 1", "スロット 1", "Slot 1", "Слот 1", "Ranura 1" } },
            { "Slot 2", new[] { "槽位 2", "Slot 2", "スロット 2", "Slot 2", "Слот 2", "Ranura 2" } },
            { "Slot 3", new[] { "槽位 3", "Slot 3", "スロット 3", "Slot 3", "Слот 3", "Ranura 3" } },
            { "Slot 4", new[] { "槽位 4", "Slot 4", "スロット 4", "Slot 4", "Слот 4", "Ranura 4" } },
            { "Slot 5", new[] { "槽位 5", "Slot 5", "スロット 5", "Slot 5", "Слот 5", "Ranura 5" } },
            { "Slot 6", new[] { "槽位 6", "Slot 6", "スロット 6", "Slot 6", "Слот 6", "Ranura 6" } },
            { "Slot 7", new[] { "槽位 7", "Slot 7", "スロット 7", "Slot 7", "Слот 7", "Ranura 7" } },
            { "Slot 8", new[] { "槽位 8", "Slot 8", "スロット 8", "Slot 8", "Слот 8", "Ranura 8" } },
            { "Slot 9", new[] { "槽位 9", "Slot 9", "スロット 9", "Slot 9", "Слот 9", "Ranura 9" } },
            { "Close the game before downloading or updating upscaler libraries.", new[] { "下载或更新超分库之前请先关闭游戏。", "Fermez le jeu avant de télécharger ou mettre à jour les bibliothèques d'upscaling.", "アップスケーラーのダウンロードまたは更新の前にゲームを終了してください。", "Feche o jogo antes de baixar ou atualizar as bibliotecas de upscaling.", "Закройте игру перед загрузкой или обновлением библиотек апскейлеров.", "Cierra el juego antes de descargar o actualizar las bibliotecas de reescalado." } },
            { "Checking latest official NVIDIA Streamline / DLSS release...", new[] { "正在检查最新的官方 NVIDIA Streamline / DLSS 版本…", "Vérification de la dernière version officielle NVIDIA Streamline / DLSS…", "最新の公式 NVIDIA Streamline / DLSS リリースを確認中…", "Verificando a versão oficial mais recente do NVIDIA Streamline / DLSS…", "Проверка последнего официального релиза NVIDIA Streamline / DLSS…", "Comprobando la última versión oficial de NVIDIA Streamline / DLSS…" } },
            { "Checking latest official AMD FidelityFX SDK release...", new[] { "正在检查最新的官方 AMD FidelityFX SDK 版本…", "Vérification de la dernière version officielle AMD FidelityFX SDK…", "最新の公式 AMD FidelityFX SDK リリースを確認中…", "Verificando a versão oficial mais recente do AMD FidelityFX SDK…", "Проверка последнего официального релиза AMD FidelityFX SDK…", "Comprobando la última versión oficial de AMD FidelityFX SDK…" } },
            { "Downloading AMD FidelityFX {0} ({1})...", new[] { "正在下载 AMD FidelityFX {0} ({1})…", "Téléchargement d'AMD FidelityFX {0} ({1})…", "AMD FidelityFX {0} ({1}) をダウンロード中…", "Baixando AMD FidelityFX {0} ({1})…", "Загрузка AMD FidelityFX {0} ({1})…", "Descargando AMD FidelityFX {0} ({1})…" } },
            { "Downloading NVIDIA Streamline {0} (~260 MB, please wait)...", new[] { "正在下载 NVIDIA Streamline {0}（约 260 MB，请稍候）…", "Téléchargement de NVIDIA Streamline {0} (~260 Mo, veuillez patienter)…", "NVIDIA Streamline {0} をダウンロード中（約260 MB、お待ちください）…", "Baixando NVIDIA Streamline {0} (~260 MB, aguarde)…", "Загрузка NVIDIA Streamline {0} (~260 МБ, подождите)…", "Descargando NVIDIA Streamline {0} (~260 MB, espera)…" } },
            { "Extracting NVIDIA DLSS 4/4.5 & FG libraries...", new[] { "正在解压 NVIDIA DLSS 4/4.5 与帧生成库…", "Extraction des bibliothèques NVIDIA DLSS 4/4.5 & FG…", "NVIDIA DLSS 4/4.5 および FG ライブラリを展開中…", "Extraindo bibliotecas NVIDIA DLSS 4/4.5 e FG…", "Распаковка библиотек NVIDIA DLSS 4/4.5 и FG…", "Extrayendo bibliotecas NVIDIA DLSS 4/4.5 y FG…" } },
            { "Download failed: {0}", new[] { "下载失败：{0}", "Échec du téléchargement : {0}", "ダウンロード失敗：{0}", "Falha no download: {0}", "Ошибка загрузки: {0}", "Error de descarga: {0}" } },
            { "A new release of Project Geo-Fortress is available: {0}", new[] { "Project Geo-Fortress 有新版本可用：{0}", "Une nouvelle version de Project Geo-Fortress est disponible : {0}", "Project Geo-Fortress の新しいリリースが利用可能です：{0}", "Uma nova versão do Project Geo-Fortress está disponível: {0}", "Доступна новая версия Project Geo-Fortress: {0}", "Hay una nueva versión disponible de Project Geo-Fortress: {0}" } },
            { " (installed: {0})", new[] { "（已安装：{0}）", " (installée : {0})", "（インストール済み：{0}）", " (instalada: {0})", " (установлена: {0})", " (instalada: {0})" } },
            { "Open the GitHub release page to download the update?", new[] { "是否打开 GitHub 发布页面下载更新？", "Ouvrir la page GitHub des versions pour télécharger la mise à jour ?", "更新をダウンロードするために GitHub リリースページを開きますか？", "Abrir a página de lançamentos do GitHub para baixar a atualização?", "Открыть страницу релизов GitHub для загрузки обновления?", "¿Abrir la página de lanzamientos de GitHub para descargar la actualización?" } },
            { "Update Available — Project Geo-Fortress", new[] { "有可用更新 — Project Geo-Fortress", "Mise à jour disponible — Project Geo-Fortress", "アップデート利用可能 — Project Geo-Fortress", "Atualização disponível — Project Geo-Fortress", "Доступно обновление — Project Geo-Fortress", "Actualización disponible — Project Geo-Fortress" } },
            { "No published GitHub releases were found yet.", new[] { "尚未找到已发布的 GitHub 版本。", "Aucune version GitHub publiée n'a encore été trouvée.", "公開済みの GitHub リリースはまだ見つかりませんでした。", "Nenhum lançamento publicado no GitHub foi encontrado ainda.", "Опубликованные релизы на GitHub пока не найдены.", "Aún no se encontraron versiones publicadas en GitHub." } },
            { "Could not reach GitHub to check for updates. Check your internet connection or visit:", new[] { "无法连接 GitHub 检查更新。请检查网络连接或访问：", "Impossible de joindre GitHub pour vérifier les mises à jour. Vérifiez votre connexion ou visitez :", "GitHub に接続して更新を確認できませんでした。インターネット接続を確認するか次をご覧ください：", "Não foi possível acessar o GitHub para verificar atualizações. Verifique sua conexão ou visite:", "Не удалось подключиться к GitHub для проверки обновлений. Проверьте интернет или откройте:", "No se pudo conectar a GitHub para buscar actualizaciones. Comprueba tu conexión o visita:" } },
            { "You are up to date ({0}).", new[] { "当前已是最新版本（{0}）。", "Vous êtes à jour ({0}).", "最新バージョンです（{0}）。", "Você já está na versão mais recente ({0}).", "У вас установлена последняя версия ({0}).", "Ya tienes la última versión ({0})." } },
            { "You are up to date.\r\n\r\nInstalled: {0}\r\nLatest release: {1}", new[] { "当前已是最新版本。\r\n\r\n已安装：{0}\r\n最新版本：{1}", "Vous êtes à jour.\r\n\r\nInstallée : {0}\r\nDernière version : {1}", "最新バージョンです。\r\n\r\nインストール済み：{0}\r\n最新リリース：{1}", "Você está atualizado.\r\n\r\nInstalada: {0}\r\nÚltima versão: {1}", "У вас последняя версия.\r\n\r\nУстановлена: {0}\r\nПоследний релиз: {1}", "Estás al día.\r\n\r\nInstalada: {0}\r\nÚltima versión: {1}" } },
            { "Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567 / SLPM-66646)", new[] { "选择 PS2 / PCSX2 记忆卡或存档文件 (SLUS-21567 / SLPM-66646)", "Sélectionner une carte mémoire ou sauvegarde PS2 / PCSX2 (SLUS-21567 / SLPM-66646)", "PS2 / PCSX2 メモリーカードまたはセーブファイルを選択 (SLUS-21567 / SLPM-66646)", "Selecionar Cartão de Memória ou Save PS2 / PCSX2 (SLUS-21567 / SLPM-66646)", "Выберите карту памяти или файл сохранения PS2 / PCSX2 (SLUS-21567 / SLPM-66646)", "Seleccionar tarjeta de memoria o guardado PS2 / PCSX2 (SLUS-21567 / SLPM-66646)" } },
            { "Select a PCSX2 Folder Memory Card or a BASLUS-21567 / BISLPM-66646 save folder", new[] { "选择 PCSX2 文件夹记忆卡或 BASLUS-21567 / BISLPM-66646 存档文件夹", "Sélectionner un dossier carte mémoire PCSX2 ou un dossier BASLUS-21567 / BISLPM-66646", "PCSX2 フォルダメモリーカードまたは BASLUS-21567 / BISLPM-66646 フォルダを選択", "Selecionar pasta de cartão de memória PCSX2 ou pasta BASLUS-21567 / BISLPM-66646", "Выберите папку карты памяти PCSX2 или папку сохранения BASLUS-21567 / BISLPM-66646", "Seleccionar carpeta de tarjeta PCSX2 o carpeta BASLUS-21567 / BISLPM-66646" } },
            { "Select a disc backup image (NTSC-U SLUS-21567 / Undub or NTSC-J SLPM-66646)", new[] { "选择光盘镜像备份 (NTSC-U SLUS-21567 / Undub 或 NTSC-J SLPM-66646)", "Sélectionner une image disque (NTSC-U SLUS-21567 / Undub ou NTSC-J SLPM-66646)", "ディスクバックアップイメージを選択 (NTSC-U SLUS-21567 / Undub または NTSC-J SLPM-66646)", "Selecionar imagem de disco (NTSC-U SLUS-21567 / Undub ou NTSC-J SLPM-66646)", "Выберите образ диска (NTSC-U SLUS-21567 / Undub или NTSC-J SLPM-66646)", "Seleccionar imagen de disco (NTSC-U SLUS-21567 / Undub o NTSC-J SLPM-66646)" } },
            { "Select the folder containing extracted Shining Force EXA disc files", new[] { "选择包含已解压的 Shining Force EXA 光盘文件的文件夹", "Sélectionner le dossier contenant les fichiers extraits de Shining Force EXA", "展開済みの Shining Force EXA ディスクファイルを含むフォルダを選択", "Selecionar a pasta com os arquivos extraídos do disco Shining Force EXA", "Выберите папку с распакованными файлами диска Shining Force EXA", "Seleccionar la carpeta con los archivos extraídos del disco Shining Force EXA" } },
        };

        public static string Tr(string enKey)
        {
            if (string.IsNullOrEmpty(enKey) || _activeLang == "en")
                return enKey;
            string[] row;
            if (!Table.TryGetValue(enKey, out row))
                return enKey;
            int idx = -1;
            switch (_activeLang)
            {
                case "zh": idx = 0; break;
                case "fr": idx = 1; break;
                case "ja": idx = 2; break;
                case "pt": idx = 3; break;
                case "ru": idx = 4; break;
                case "es": idx = 5; break;
                default: return enKey;
            }
            return (idx >= 0 && idx < row.Length && !string.IsNullOrEmpty(row[idx])) ? row[idx] : enKey;
        }
    }
}
