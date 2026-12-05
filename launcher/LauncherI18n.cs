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
            { "Performance overlay (F3)", new[] { "性能监视器 (F3)", "Compteur perf (F3)", "パフォーマンス表示 (F3)", "Monitor de FPS (F3)", "Монитор FPS (F3)", "Monitor de FPS (F3)" } },
            { "Button prompts", new[] { "按键提示风格", "Icônes de boutons", "ボタン表記", "Ícones dos botões", "Подсказки кнопок", "Iconos de botones" } },
            { "Hide gameplay HUD (F2)", new[] { "隐藏游戏HUD (F2)", "Masquer le HUD (F2)", "HUD非表示 (F2)", "Ocultar HUD (F2)", "Скрыть HUD (F2)", "Ocultar HUD (F2)" } },
            { "Skip intro", new[] { "跳过开场画面", "Passer l'intro", "イントロスキップ", "Pular intro", "Пропуск заставки", "Saltar intro" } },
            { "Auto-load savestate", new[] { "启动自动读档", "Chargement auto", "起動時ステート読込", "Carregar estado ao iniciar", "Автозагрузка слота", "Cargar estado al iniciar" } },
            { "Hide launcher window while playing", new[] { "游戏运行时隐藏启动器窗口", "Masquer le lanceur pendant le jeu", "プレイ中はランチャーを隠す", "Ocultar inicializador durante o jogo", "Скрывать лаунчер во время игры", "Ocultar lanzador al jugar" } },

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
            { "Mailbox (fast)", new[] { "Mailbox (低延迟)", "Mailbox (rapide)", "Mailbox (低遅延)", "Mailbox (rápido)", "Mailbox (быстрый)", "Mailbox (rápido)" } },
            { "Off (timer / VRR)", new[] { "关 (定时 / VRR)", "Désactivé (VRR)", "オフ (タイマー / VRR)", "Desligado (VRR)", "Выкл (таймер / VRR)", "Desactivado (VRR)" } },
            { "Match Hz", new[] { "匹配刷新率", "Fréq. écran", "画面Hz一致", "Igualar Hz", "Частота экрана", "Igualar Hz" } },
            { "Off (Sharp)", new[] { "关（锐利）", "Désactivé (Net)", "オフ（シャープ）", "Desligado (Nítido)", "Выкл (чёткий)", "Desactivado (Nítido)" } },
            { "On (Bilinear)", new[] { "开（双线性）", "Activé (Bilinéaire)", "オン（バイリニア）", "Ligado (Bilinear)", "Вкл (билинейный)", "Activado (Bilineal)" } },
            { "Thin (HD)", new[] { "细线条 (HD)", "Fin (HD)", "細め (HD)", "Fino (HD)", "Тонкие (HD)", "Fino (HD)" } },
            { "Original (PS2)", new[] { "原版 (PS2)", "Original (PS2)", "オリジナル (PS2)", "Original (PS2)", "Оригинал (PS2)", "Original (PS2)" } },
            { "Match draw dist.", new[] { "随视距调整", "Selon distance", "描画距離に連動", "Seguir distância", "По дальности", "Según distancia" } },
            { "Light", new[] { "轻度", "Léger", "軽め", "Leve", "Лёгкий", "Suave" } },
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
            { "Nearest-neighbor (sharp) or area-filtered (smooth) window scaling.", new[] { "锐利临近像素缩放或平滑区域过滤缩放。", "Mise à l'échelle nette (pixels) ou lissée (filtrage de zone).", "シャープな最近傍補間または滑らかなエリアフィルター。", "Escala nítida por pixel ou suavizada por área.", "Чёткое пиксельное масштабирование или плавная фильтрация.", "Escalado nítido por píxeles o suavizado por área." } },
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
            { "Cross-vendor ReBLUR, NVIDIA DLSS Ray Reconstruction, or fast SVGF.", new[] { "跨厂商 ReBLUR、NVIDIA DLSS 光线重建或高速 SVGF。", "ReBLUR universel, NVIDIA DLSS Ray Reconstruction ou SVGF rapide.", "汎用ReBLUR、NVIDIA DLSS RR、または軽量SVGF。", "ReBLUR universal, NVIDIA DLSS Ray Reconstruction ou SVGF rápido.", "Универсальный ReBLUR, NVIDIA DLSS Ray Reconstruction или быстрый SVGF.", "ReBLUR universal, NVIDIA DLSS Ray Reconstruction o SVGF rápido." } },
            { "Overall game audio output volume (0% to 100%).", new[] { "游戏全局音频输出音量（0% 至 100%）。", "Volume global de la sortie audio du jeu (0% à 100%).", "ゲーム全体の出力音量（0%〜100%）。", "Volume geral de saída de áudio do jogo (0% a 100%).", "Общая громкость звука игры (от 0% до 100%).", "Volumen general de salida de audio del juego (0% a 100%)." } },
            { "Mute all game audio output (in-game shortcut: M).", new[] { "静音所有游戏音频输出（游戏内快捷键：M）。", "Coupe entièrement le son du jeu (raccourci : M).", "ゲームの全音声をミュートします（ゲーム内：M）。", "Silencia todo o áudio do jogo (atalho: M).", "Отключить весь звук в игре (клавиша в игре: M).", "Silencia todo el audio del juego (atajo: M)." } },
            { "Interface language for the launcher and in-game menu (Auto detects OS language).", new[] { "启动器与游戏内菜单界面语言（自动检测系统语言）。", "Langue du lanceur et du menu en jeu (Auto détecte le système).", "ランチャーとゲーム内メニューの表示言語（自動はOS言語）。", "Idioma do inicializador e menu no jogo (Auto detecta o sistema).", "Язык лаунчера и внутриигрового меню (Авто определяет язык системы).", "Idioma del lanzador y menú en juego (Auto detecta el sistema)." } },
            { "On-screen FPS, frame time and hardware telemetry mode (hotkey: F3).", new[] { "屏幕 FPS、帧时间与硬件监控模式（快捷键：F3）。", "Mode d'affichage FPS, temps d'image et télémétrie (touche F3).", "FPS・フレームタイム・ハードウェア統計の表示モード（F3）。", "Modo de exibição de FPS, tempo de quadro e telemetria (F3).", "Режим отображения FPS, времени кадра и телеметрии (F3).", "Modo de FPS, tiempo de cuadro y telemetría de hardware (F3)." } },
            { "Hide gameplay HUD while keeping dialogs and menus visible (hotkey: F2).", new[] { "隐藏战斗与探索 HUD，保留对话与菜单（快捷键：F2）。", "Masque le HUD en jeu tout en gardant dialogues et menus (F2).", "会話・メニューを維持したままゲームHUDを非表示（F2）。", "Oculta o HUD mantendo diálogos e menus visíveis (F2).", "Скрывает боевой HUD, сохраняя диалоги и меню (F2).", "Oculta el HUD manteniendo diálogos y menús visibles (F2)." } },
            { "Automatically skip boot logos, opening movie, or both on startup.", new[] { "启动时自动跳过品牌标志、开场动画或两者。", "Passe automatiquement les logos et/ou la cinématique d'intro.", "起動時のロゴやOPムービーを自動でスキップします。", "Pula automaticamente os logotipos e/ou o vídeo de abertura.", "Автоматически пропускает логотипы и/или вступительный ролик.", "Salta automáticamente los logos y/o el video de apertura." } },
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
