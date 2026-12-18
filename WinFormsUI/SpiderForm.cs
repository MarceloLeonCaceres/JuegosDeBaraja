using Baraja;
using Baraja.Commands;
using Baraja.Implementaciones;
using Baraja.Implementaciones.Spider;
using Baraja.Interfaces;
using System.Drawing.Imaging;

namespace WinFormsUI;

public partial class SpiderForm : Form
{
    private SpiderGameTable _gameTable;
    private GameManager _gameManager;
    private IDealer _dealer;

    // Puente entre la UI y el motor
    private readonly Dictionary<PictureBox, PlayableCard> _pbToCard = new();
    private readonly Dictionary<PictureBox, SpiderTableauColumn> _pbToColumn = new();

    private PictureBox _pbStock;
    private Label _lblStockCount;

    // Estado temporal del Mouse
    private List<PictureBox> _draggedPbs = new();
    private SpiderTableauColumn _sourceColumn;
    private Point _mouseOffset;
    private int StockStartX = 50;
    private int StockStartY = 30; // Más arriba que BoardStartY (200)

    private int BoardStartX;
    private int BoardStartY;
    private int CardWidth;
    private int CardHeight;
    private int ColumnSpacing;
    private List<PictureBox> _hoveredPbs = new();

    // Controles persistentes de las fundaciones
    private readonly List<PictureBox> _pbFoundations = new();
    // Constantes de diseño para las Fundaciones (Alineadas con el StockPile)
    private int FoundationStartX; // Separado del mazo
    private int FoundationStartY;
    private int FoundationSpacing;   // Espacio entre cada fundación

    // Bloquea la UI mientras hay cartas volando
    private bool _isAnimating = false;
    private GameDifficulty _currentDifficulty = GameDifficulty.Easy;
    private int _currentSeed;

    // Barra de estado para mostrar movimientos y tiempo
    private StatusStrip _statusStrip;
    private ToolStripStatusLabel _lblMoves;
    private ToolStripStatusLabel _lblTime;
    private ToolStripButton _btnPause = null!;
    // Cronómetro y estado de pausa
    private System.Windows.Forms.Timer _gameTimer;
    private int _elapsedSeconds;
    private bool _isPaused = false;
    private Panel _pnlPauseOverlay = null!;
    private Label _lblPauseTitle = null!;
    private Button _btnOverlayResume = null!;
    // Theme y opciones de vista
    private GameTheme _currentTheme = GameTheme.Dark;
    private bool _showHiddenCards = false;
    private bool _showStockPreview = false;
    private ToolStripMenuItem _miShowHiddenCards = null!;
    private ToolStripMenuItem _miPeekNextDeal = null!;
    private readonly Dictionary<string, Bitmap> _dimmedCardCache = new();
    private Panel _pnlStockPreview = null!;
    private Label _lblStockPreviewTitle = null!;
    private Button _btnStockPreviewDeal = null!;
    private Button _btnStockPreviewClose = null!;
    private readonly List<PictureBox> _stockPreviewCardPbs = new();
    private ToolTip _uiToolTip = null!;
    public SpiderForm()
    {
        InitializeComponent();

        // 1. FUNDAMENTAL: Permite que el formulario escuche el teclado a nivel global
        this.KeyPreview = true;
        this.KeyDown += SpiderForm_KeyDown;

        // 1. FUNDAMENTAL: Evita el parpadeo negro al redimensionar WinForms
        this.DoubleBuffered = true;

        // 2. Tamaño inicial sugerido de la ventana
        this.MinimumSize = new Size(800, 600);
        this.Size = new Size(1200, 800); // Esto calculará una escala ~1.2 de inicio

        // 3. Suscribir evento de cambio de tamaño y cierre
        this.SizeChanged += SpiderForm_SizeChanged;
        this.FormClosed += SpiderForm_FormClosed;

        InitializeMenu();
        InitializeStatusBar();
        InitializePauseOverlay();
        InitializeStockPreview();

        // Empezar por defecto en Personalizado
        StartBrandNewGame(GameDifficulty.Personalizado);
    }
    private void Form1_Load(object sender, EventArgs e)
    {

    }
    private void RenderBoard()
    {
        // Limpiar controles anteriores
        foreach (var pb in _pbToCard.Keys)
        {
            this.Controls.Remove(pb);
            pb.Dispose();
        }
        _pbToCard.Clear();
        _pbToColumn.Clear();

        RenderStockPile();
        RenderFoundations();

        int startX = BoardStartX;
        int startY = BoardStartY;
        int cardWidth = CardWidth;
        int cardHeight = CardHeight;
        int colSpacing = ColumnSpacing;

        // Renderizar Columnas
        for (int i = 0; i < _gameTable.Columns.Count; i++)
        {
            var column = _gameTable.Columns[i];
            int currentY = startY;

            foreach (var card in column.Cards)
            {
                var pb = new PictureBox
                {
                    Width = cardWidth,
                    Height = cardHeight,
                    Left = startX + (i * colSpacing),
                    Top = currentY,
                    SizeMode = PictureBoxSizeMode.StretchImage,
                    Image = GetCardImage(card), // Método que lee de Properties.Resources
                    Cursor = (!_isPaused && card.IsFaceUp) ? Cursors.Hand : Cursors.Default
                };

                // Suscribir eventos de mouse
                pb.MouseDown += Card_MouseDown;
                pb.MouseMove += Card_MouseMove;
                pb.MouseUp += Card_MouseUp;

                pb.MouseEnter += Card_MouseEnter;
                pb.MouseLeave += Card_MouseLeave;
                // Registrar en diccionarios
                _pbToCard[pb] = card;
                _pbToColumn[pb] = column;

                this.Controls.Add(pb);
                pb.BringToFront(); // Crucial para que se apilen correctamente

                currentY += GetCardVerticalOffset(card.IsFaceUp);
            }
        }

        RenderStockPreview();

        if (_isPaused && _pnlPauseOverlay != null)
        {
            PositionPauseOverlay();
            _pnlPauseOverlay.BringToFront();
        }
    }

    private int GetCardVerticalOffset(bool isFaceUp)
    {
        const int yOffsetTapada = 10;
        const int yOffsetDescubierta = 25;
        return (isFaceUp || _showHiddenCards) ? yOffsetDescubierta : yOffsetTapada;
    }

    private Image GetCardImage(PlayableCard card)
    {
        string themeSuffix = _currentTheme == GameTheme.Dark ? "_Dark" : "";

        // 1. Carta boca abajo: dorso normal o cara atenuada en modo Tablero Abierto
        if (!card.IsFaceUp)
        {
            if (_showHiddenCards)
            {
                return GetDimmedCardImage(card);
            }

            var backImage = Properties.Resources.ResourceManager.GetObject($"CardBack{themeSuffix}");
            return (Image)backImage ?? Properties.Resources.CardBack;
        }

        // 2. Carta descubierta
        return GetFaceUpCardImage(card.Card);
    }

    private Image GetFaceUpCardImage(Card card)
    {
        string themeSuffix = _currentTheme == GameTheme.Dark ? "_Dark" : "";
        string resourceName = $"{card.Suit}_{card.Rank}{themeSuffix}";
        var image = (Image?)Properties.Resources.ResourceManager.GetObject(resourceName);

        if (image == null) return CreateFallbackCardImage(resourceName);
        return image;
    }

    private Image GetDimmedCardImage(PlayableCard card)
    {
        string themeSuffix = _currentTheme == GameTheme.Dark ? "_Dark" : "";
        string resourceName = $"{card.Card.Suit}_{card.Card.Rank}{themeSuffix}";

        if (_dimmedCardCache.TryGetValue(resourceName, out var cached))
        {
            return cached;
        }

        using Image baseImage = (Image?)Properties.Resources.ResourceManager.GetObject(resourceName)
            ?? CreateFallbackCardImage(resourceName);

        var dimmed = CreateDimmedCardImage(baseImage);
        _dimmedCardCache[resourceName] = dimmed;
        return dimmed;
    }

    private static Bitmap CreateDimmedCardImage(Image source)
    {
        var bmp = new Bitmap(source.Width, source.Height);
        using var g = Graphics.FromImage(bmp);

        // Atenuamos brillo con un ligero tono frío para distinguir claramente cartas ocultas en ambos temas
        var colorMatrix = new ColorMatrix(new float[][]
        {
            new float[] { 0.62f, 0f,    0f,    0f, 0f },
            new float[] { 0f,    0.62f, 0f,    0f, 0f },
            new float[] { 0f,    0f,    0.66f, 0f, 0f },
            new float[] { 0f,    0f,    0f,    1f, 0f },
            new float[] { 0.02f, 0.04f, 0.08f, 0f, 1f }
        });

        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(colorMatrix);

        g.DrawImage(
            source,
            new Rectangle(0, 0, bmp.Width, bmp.Height),
            0, 0, source.Width, source.Height,
            GraphicsUnit.Pixel,
            attributes
        );

        // Borde sutil para reforzar visualmente que la carta sigue bloqueada/oculta
        using var borderPen = new Pen(Color.FromArgb(140, 110, 135, 170), 2f);
        g.DrawRectangle(borderPen, 1, 1, bmp.Width - 3, bmp.Height - 3);

        return bmp;
    }

    private void SpiderForm_FormClosed(object? sender, FormClosedEventArgs e)
    {
        foreach (var bmp in _dimmedCardCache.Values)
        {
            bmp.Dispose();
        }
        _dimmedCardCache.Clear();

        ClearStockPreviewCards();
        _uiToolTip?.Dispose();
    }

    // Método salvavidas: Dibuja una carta en blanco con el nombre escrito
    private Image CreateFallbackCardImage(string cardName)
    {
        var bmp = new Bitmap(CardWidth > 0 ? CardWidth : 71, CardHeight > 0 ? CardHeight : 96);
        using var g = Graphics.FromImage(bmp);

        // Seleccionar colores según el tema
        Color bgColor = _currentTheme == GameTheme.Dark ? Color.FromArgb(60, 60, 60) : Color.White;
        Color textColor = _currentTheme == GameTheme.Dark ? Color.White : Color.Black;
        Pen borderPen = _currentTheme == GameTheme.Dark ? Pens.Gray : Pens.Black;

        // Dibujar fondo y borde
        g.Clear(bgColor);
        g.DrawRectangle(borderPen, 0, 0, bmp.Width - 1, bmp.Height - 1);

        // Escribir el nombre de la carta
        var font = new Font("Segoe UI", 9, FontStyle.Bold);
        var rect = new RectangleF(5, 30, bmp.Width - 10, 40);

        g.DrawString(cardName, font, new SolidBrush(textColor), rect);

        return bmp;
    }

    private void Card_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggedPbs.Count == 0 || _isPaused) return;

        // Mover en bloque calculando el delta
        int deltaX = e.X - _mouseOffset.X;
        int deltaY = e.Y - _mouseOffset.Y;

        foreach (var pb in _draggedPbs)
        {
            pb.Left += deltaX;
            pb.Top += deltaY;
        }
    }

    private void Card_MouseUp(object sender, MouseEventArgs e)
    {
        if (_draggedPbs.Count == 0 || _isAnimating || _isPaused) return;

        var targetPb = _draggedPbs.First();
        var destinationColumn = GetColumnUnderMouse(targetPb);

        if (destinationColumn != null && destinationColumn != _sourceColumn)
        {
            var cardsToMove = _draggedPbs.Select(pb => _pbToCard[pb]).ToList();
            var moveCommand = new SpiderMoveCommand(cardsToMove, _sourceColumn, destinationColumn);
            var macro = new SpiderMacroCommand();

            // 1. Ejecutar el movimiento físico primero
            var result = moveCommand.Execute();
            if (result.IsSuccess)
            {
                macro.AddCommand(moveCommand);
                _draggedPbs.Clear();
                _sourceColumn = null;
                RenderBoard();

                // 2. Evaluar y animar (le pasamos el macro en curso)
                CheckAndAnimateCompletedSuits(macro, () =>
                {
                    // 3. Guardar el bloque entero en el historial como 1 solo paso
                    _gameManager.TryExecuteMove(macro);
                    UpdateStatusBar();
                    RenderBoard();
                    CheckForVictory();
                });

                return;
            }
        }

        _draggedPbs.Clear();
        _sourceColumn = null;
        RenderBoard();
    }

    private SpiderTableauColumn? GetColumnUnderMouse(PictureBox topDraggedCard)
    {
        // 1. Calculamos el centro exacto de la carta arrastrada
        int cardCenterX = topDraggedCard.Left + (CardWidth / 2);
        int cardCenterY = topDraggedCard.Top + (CardHeight / 2);

        // 2. Si el jugador suelta las cartas muy arriba del tablero (ej. sobre los botones), ignoramos
        if (cardCenterY < BoardStartY - (CardHeight / 2))
        {
            return null;
        }

        // 3. Iterar sobre las columnas para ver en cuál "encaja" el centro X
        for (int i = 0; i < _gameTable.Columns.Count; i++)
        {
            // Calculamos el borde izquierdo y derecho de la columna visual
            int columnLeftEdge = BoardStartX + (i * ColumnSpacing);
            int columnRightEdge = columnLeftEdge + CardWidth;

            // Tolerancia UX: Agregamos 15 píxeles de margen a los lados para 
            // que el jugador no tenga que ser microscópicamente preciso
            int dropMargin = 15;

            bool isInsideHorizontalBounds =
                cardCenterX >= (columnLeftEdge - dropMargin) &&
                cardCenterX <= (columnRightEdge + dropMargin);

            if (isInsideHorizontalBounds)
            {
                return _gameTable.Columns[i];
            }
        }

        // Si soltó las cartas en el espacio vacío entre dos columnas lejanas o fuera de la pantalla
        return null;
    }
    // Llama a este método al principio de tu RenderBoard() existente
    private void RenderStockPile()
    {
        // 1. Si no existen, los inicializamos (solo ocurre en el primer render)
        if (_pbStock == null)
        {
            _pbStock = new PictureBox
            {
                Width = CardWidth,
                Height = CardHeight,
                Left = StockStartX,
                Top = StockStartY,
                SizeMode = PictureBoxSizeMode.StretchImage,
                Cursor = Cursors.Hand
            };
            _pbStock.MouseClick += StockPile_MouseClick;
            _uiToolTip.SetToolTip(
                _pbStock,
                "Clic izquierdo: repartir 10 cartas | Clic derecho: espiar próxima repartida (Ctrl+E)");
            this.Controls.Add(_pbStock);

            _lblStockCount = new Label
            {
                Left = StockStartX + CardWidth + 10,
                Top = StockStartY + (CardHeight / 2) - 10,
                AutoSize = true,
                Font = new Font("Segoe UI", 10, FontStyle.Bold),
                ForeColor = Color.Black // Cambia a White si tu fondo de ventana es oscuro
            };
            this.Controls.Add(_lblStockCount);
        }

        // 2. Actualizamos la apariencia según las cartas restantes
        if (_gameTable.CardsLeftInStock > 0)
        {
            _pbStock.Image = Properties.Resources.CardBack;
            _pbStock.BorderStyle = BorderStyle.None;
            _pbStock.Cursor = _isPaused ? Cursors.Default : Cursors.Hand;
            _lblStockCount.Text = $"{_gameTable.CardsLeftInStock} cartas";
            _lblStockCount.Visible = true;
        }
        else
        {
            // Mazo vacío: Recuadro transparente
            _pbStock.Image = null;
            _pbStock.BorderStyle = BorderStyle.FixedSingle;
            _pbStock.Cursor = Cursors.Default;
            _lblStockCount.Visible = false;
        }

        // 3. Forzar que se vean por encima de cualquier otro control
        _pbStock.BringToFront();
        _lblStockCount.BringToFront();
    }
    private void StockPile_MouseClick(object? sender, MouseEventArgs e)
    {
        if (_isAnimating || _isPaused || _gameTable.IsGameWon) return;

        if (e.Button == MouseButtons.Right)
        {
            if (_gameTable.CardsLeftInStock > 0)
            {
                SetStockPreviewVisible(!_showStockPreview);
            }
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            DealFromStock();
        }
    }

    private void DealFromStock()
    {
        if (_isAnimating || _isPaused || _gameTable.IsGameWon) return;

        var dealCommand = new SpiderDealCommand(_gameTable, _dealer);
        var macro = new SpiderMacroCommand();

        var result = dealCommand.Execute();
        if (result.IsSuccess)
        {
            // Ocultamos temporalmente el panel de vista previa durante el vuelo de las cartas
            if (_pnlStockPreview != null)
            {
                _pnlStockPreview.Visible = false;
            }

            macro.AddCommand(dealCommand);

            var animations = new List<(PictureBox, Point, Point)>();
            var tempPbs = new List<PictureBox>();

            // Configuración de las 10 cartas que van a volar
            for (int i = 0; i < 10; i++)
            {
                var column = _gameTable.Columns[i];
                var newCard = column.Cards.Last(); // La carta que acaba de caer lógicamente

                // Calcular a dónde tiene que caer en la pantalla
                int targetY = BoardStartY;

                for (int c = 0; c < column.Cards.Count - 1; c++)
                {
                    targetY += GetCardVerticalOffset(column.Cards[c].IsFaceUp);
                }
                int targetX = BoardStartX + (i * ColumnSpacing);

                // Crear la carta visual temporal en el mazo
                var tempPb = new PictureBox
                {
                    Width = CardWidth,
                    Height = CardHeight,
                    Location = new Point(StockStartX, StockStartY),
                    SizeMode = PictureBoxSizeMode.StretchImage,
                    Image = GetCardImage(newCard)
                };

                this.Controls.Add(tempPb);
                tempPb.BringToFront();
                tempPbs.Add(tempPb);

                animations.Add((tempPb, tempPb.Location, new Point(targetX, targetY)));
            }

            // Iniciar vuelo
            AnimateCards(animations, () =>
            {
                // Al llegar, borramos las temporales
                foreach (var pb in tempPbs) { this.Controls.Remove(pb); pb.Dispose(); }

                // Renderizamos las reales (que ya están en _gameTable)
                RenderBoard();

                // Revisamos si esto provocó completar un palo y animamos
                CheckAndAnimateCompletedSuits(macro, () =>
                {
                    _gameManager.TryExecuteMove(macro);
                    UpdateStatusBar();
                    RenderBoard();
                    CheckForVictory();
                });
            });
        }
        else
        {
            MessageBox.Show(result.ErrorMessage, "Aviso", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Card_MouseEnter(object? sender, EventArgs e)
    {
        if (_isAnimating || _isPaused || _gameTable.IsGameWon) return;

        var pb = sender as PictureBox;
        if (pb == null || _draggedPbs.Count > 0) return;

        var column = _pbToColumn[pb];

        // 1. Obtener los PictureBox SOLO de esta columna, ordenados de arriba hacia abajo
        var pbsInColumn = _pbToColumn.Where(kvp => kvp.Value == column)
                                     .Select(kvp => kvp.Key)
                                     .OrderBy(p => p.Top)
                                     .ToList();

        // 2. Encontrar la posición exacta de este control en la columna
        int index = pbsInColumn.IndexOf(pb);

        // 3. Obtener las cartas lógicas que corresponden a estas posiciones
        var cardsToTest = column.Cards.Skip(index).ToList();

        // 4. Preguntar al motor si este bloque específico es válido
        if (column.CanExtract(cardsToTest).IsSuccess)
        {
            // Solo iluminar los PictureBox físicos que están debajo del ratón
            _hoveredPbs = pbsInColumn.Skip(index).ToList();

            foreach (var hPb in _hoveredPbs)
            {
                hPb.Cursor = Cursors.Hand;
                hPb.BackColor = Color.DeepSkyBlue;
                hPb.Padding = new Padding(2);
            }
        }
        else
        {
            pb.Cursor = Cursors.Default;
        }
    }

    private void Card_MouseDown(object sender, MouseEventArgs e)
    {
        if (_isAnimating || _isPaused || _gameTable.IsGameWon) return;

        if (e.Button != MouseButtons.Left) return;

        var pb = (PictureBox)sender;
        _sourceColumn = _pbToColumn[pb];

        // 1. Misma lógica: aislar visualmente los controles de esta columna
        var pbsInColumn = _pbToColumn.Where(kvp => kvp.Value == _sourceColumn)
                                     .Select(kvp => kvp.Key)
                                     .OrderBy(p => p.Top)
                                     .ToList();

        int index = pbsInColumn.IndexOf(pb);
        var cardsToMove = _sourceColumn.Cards.Skip(index).ToList();

        var extractResult = _sourceColumn.CanExtract(cardsToMove);
        if (!extractResult.IsSuccess) return;

        _mouseOffset = e.Location;

        // 2. Asignar al arrastre únicamente los PictureBox correspondientes
        _draggedPbs = pbsInColumn.Skip(index).ToList();

        foreach (var draggedPb in _draggedPbs)
        {
            draggedPb.BringToFront();
        }
    }
    private void Card_MouseLeave(object? sender, EventArgs e)
    {
        ClearHoveredCards();
    }

    private void ClearHoveredCards()
    {
        // Apagar el efecto de todas las cartas que estaban iluminadas
        foreach (var hPb in _hoveredPbs)
        {
            hPb.Cursor = Cursors.Default;
            hPb.BackColor = Color.Transparent;
            hPb.Padding = new Padding(0);
        }

        _hoveredPbs.Clear();
    }
    private void SpiderForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_isAnimating || _gameTable.IsGameWon) return;// <--- BLOQUEO DE VICTORIA

        // Atajo de teclado: P para pausar / reanudar
        if (!e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.P)
        {
            e.SuppressKeyPress = true;
            TogglePause();
            return;
        }

        if (_isPaused) return;

        // Escape cierra la vista previa de la próxima repartida
        if (!e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Escape && _showStockPreview)
        {
            e.SuppressKeyPress = true;
            SetStockPreviewVisible(false);
            return;
        }

        // Detectar la combinación exacta: Ctrl presionado y la tecla Z
        if (e.Control && e.KeyCode == Keys.Z)
        {
            // Evita el sonido de "beep" molesto de Windows al usar atajos no nativos
            e.SuppressKeyPress = true;

            // 1. El motor hace la magia: 
            // Devuelve las cartas al origen, saca palos de la fundación 
            // y "destapa" las cartas correspondientes.
            _gameManager.UndoLastMove();

            // 2. La UI simplemente se sincroniza con el estado actual del núcleo
            RenderBoard();
            UpdateStatusBar();
        }
    }
    private void RenderFoundations()
    {
        // 1. Inicializar los 8 controles solo la primera vez
        if (_pbFoundations.Count == 0)
        {
            for (int i = 0; i < 8; i++)
            {
                var pb = new PictureBox
                {
                    Width = CardWidth,
                    Height = CardHeight,
                    Left = FoundationStartX + (i * FoundationSpacing),
                    Top = FoundationStartY,
                    SizeMode = PictureBoxSizeMode.StretchImage,
                    BorderStyle = BorderStyle.FixedSingle, // Borde sutil para zonas vacías
                    BackColor = Color.Transparent
                };

                _pbFoundations.Add(pb);
                this.Controls.Add(pb);
            }
        }

        // 2. Actualizar la apariencia de cada fundación según el estado del núcleo
        for (int i = 0; i < _gameTable.Foundations.Count; i++)
        {
            var foundation = _gameTable.Foundations[i];
            var pb = _pbFoundations[i];

            if (foundation.Cards.Count > 0)
            {
                // Si hay un palo completado, mostramos la carta superior (el As)
                var topCard = foundation.Cards.Last();

                pb.Image = GetCardImage(topCard);
                pb.BorderStyle = BorderStyle.None; // Quitamos el borde porque hay una carta
            }
            else
            {
                // Si está vacía, nos aseguramos de limpiarla (útil para el Undo)
                pb.Image = null;
                pb.BorderStyle = BorderStyle.FixedSingle;
            }

            pb.BringToFront();
        }
    }
    private void CheckForVictory()
    {
        // Consultamos al motor si las 8 fundaciones están llenas
        if (_gameTable.IsGameWon)
        {
            _gameTimer.Stop(); // Detenemos el cronómetro al ganar
            _isPaused = false;
            if (_pnlPauseOverlay != null) _pnlPauseOverlay.Visible = false;
            if (_btnPause != null)
            {
                _btnPause.Enabled = false;
                UpdatePauseButtonAppearance();
            }
            UpdateTimeLabel();
            // Mostramos el mensaje y capturamos la respuesta
            var result = MessageBox.Show(
                "¡Felicidades! Has completado todos los palos y ganado el juego de Spider Solitaire.\n\n¿Quieres jugar una nueva partida?",
                "¡Victoria!",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information
            );

            if (result == DialogResult.Yes)
            {
                // Reutilizamos el método que ya tienes para limpiar y crear una mesa nueva
                StartBrandNewGame(_currentDifficulty);
            }
        }
    }
    private void AnimateCards(List<(PictureBox Pb, Point Start, Point End)> animations, Action onComplete)
    {
        _isAnimating = true;

        int steps = 20; // Cantidad de fotogramas
        int currentStep = 0;
        int interval = 15; // Milisegundos por fotograma (aprox 60 FPS)

        var timer = new System.Windows.Forms.Timer { Interval = interval };
        timer.Tick += (s, e) =>
        {
            currentStep++;

            // Cálculo de progreso de 0.0 a 1.0
            double progress = (double)currentStep / steps;

            // Efecto "Ease-Out" (frena suavemente al llegar)
            double easeProgress = 1 - Math.Pow(1 - progress, 3);

            foreach (var anim in animations)
            {
                if (anim.Pb.IsDisposed) continue;

                int newX = (int)(anim.Start.X + (anim.End.X - anim.Start.X) * easeProgress);
                int newY = (int)(anim.Start.Y + (anim.End.Y - anim.Start.Y) * easeProgress);
                anim.Pb.Location = new Point(newX, newY);
            }

            if (currentStep >= steps)
            {
                timer.Stop();
                timer.Dispose();
                _isAnimating = false;
                onComplete?.Invoke(); // Ejecutar lógica al terminar
            }
        };
        timer.Start();
    }
    private void CheckAndAnimateCompletedSuits(SpiderMacroCommand macro, Action onAllComplete)
    {
        var columnsToAnimate = _gameTable.Columns.Where(c => c.HasCompletedSuitRun()).ToList();

        if (columnsToAnimate.Count == 0)
        {
            onAllComplete?.Invoke();
            return;
        }

        var animations = new List<(PictureBox, Point, Point)>();
        int emptyFoundationIndex = _gameTable.Foundations.ToList().FindIndex(f => f.Cards.Count == 0);

        foreach (var col in columnsToAnimate)
        {
            var pbsToAnimate = _pbToColumn.Where(kvp => kvp.Value == col)
                                          .OrderBy(kvp => kvp.Key.Top)
                                          .Select(kvp => kvp.Key)
                                          .TakeLast(13).ToList();

            int targetX = FoundationStartX + (emptyFoundationIndex * FoundationSpacing);
            int targetY = FoundationStartY;

            foreach (var pb in pbsToAnimate)
            {
                pb.BringToFront();
                animations.Add((pb, pb.Location, new Point(targetX, targetY)));
            }
            emptyFoundationIndex++;
        }

        AnimateCards(animations, () =>
        {
            // 1. Ejecutamos la lógica en el núcleo
            var completeCmd = new SpiderCompleteSuitCommand(_gameTable);
            completeCmd.Execute();

            // 2. Lo añadimos a la transacción
            macro.AddCommand(completeCmd);

            onAllComplete?.Invoke();
        });
    }
    private void CalculateDimensions()
    {
        // 1. Calculamos el factor de escala basándonos en el ancho de la ventana
        // Usamos un ancho base de 1000px como referencia para escala 1.0
        float scale = this.ClientSize.Width / 1000f;

        // Limitamos la escala para que no sea microscópica ni absurdamente gigante
        scale = Math.Max(0.6f, Math.Min(3.0f, scale));

        // 2. Aplicamos la escala a todas las medidas del tablero
        CardWidth = (int)(71 * scale);
        CardHeight = (int)(96 * scale);
        ColumnSpacing = (int)(90 * scale);

        StockStartX = (int)(50 * scale);
        StockStartY = (int)(50 * scale);

        BoardStartX = (int)(50 * scale);

        // Damos más espacio vertical si la carta es más grande
        BoardStartY = StockStartY + CardHeight + (int)(30 * scale);

        FoundationStartX = StockStartX + (int)(200 * scale);
        FoundationSpacing = CardWidth + (int)(10 * scale);
    }
    private void SpiderForm_SizeChanged(object? sender, EventArgs e)
    {
        // Cuando el usuario estira la ventana, recalculamos la matemática y redibujamos
        if (_gameTable != null)
        {
            CalculateDimensions();
            RenderBoard();
        }
    }
    private void InitializeMenu()
    {
        var menuStrip = new MenuStrip();

        menuStrip.Items.Add(CreateGameMenu());
        menuStrip.Items.Add(CreateViewMenu());
        menuStrip.Items.Add(CreateJuegoDefaultMenuItem());

        MainMenuStrip = menuStrip;
        Controls.Add(menuStrip);
    }

    private ToolStripMenuItem CreateGameMenu()
    {
        var gameMenu = new ToolStripMenuItem("Elegir Partida");

        gameMenu.DropDownItems.Add(CreateNewGameMenu());
        gameMenu.DropDownItems.Add(new ToolStripSeparator());
        gameMenu.DropDownItems.Add(CreateRestartMenuItem());

        return gameMenu;
    }

    private ToolStripMenuItem CreateNewGameMenu()
    {
        var newGameMenu = new ToolStripMenuItem("Dificultad...");

        newGameMenu.DropDownItems.Add(
            CreateDifficultyMenuItem("Fácil (1 Palo - Picas)", GameDifficulty.Easy));

        newGameMenu.DropDownItems.Add(
            CreateDifficultyMenuItem("Medio (2 Palos - Picas y Corazones)", GameDifficulty.Medium));

        newGameMenu.DropDownItems.Add(
            CreateDifficultyMenuItem("Personalizado (sorpresa!)", GameDifficulty.Personalizado));

        newGameMenu.DropDownItems.Add(
            CreateDifficultyMenuItem("Difícil (4 Palos)", GameDifficulty.Hard));

        return newGameMenu;
    }

    private ToolStripMenuItem CreateDifficultyMenuItem(
        string text,
        GameDifficulty difficulty)
    {
        var menuItem = new ToolStripMenuItem(text);

        menuItem.Click += (s, e) =>
        {
            if (ConfirmRestart())
                StartBrandNewGame(difficulty);
        };

        return menuItem;
    }
    private ToolStripMenuItem CreateJuegoDefaultMenuItem()
    {
        var menuItem = new ToolStripMenuItem("Nuevo Juego");

        menuItem.Click += (s, e) =>
        {
            StartBrandNewGame(GameDifficulty.Medium);
        };

        return menuItem;
    }

    private ToolStripMenuItem CreateRestartMenuItem()
    {
        var restartMenuItem = new ToolStripMenuItem(
            "Reiniciar Partida (Misma Baraja)");

        restartMenuItem.Click += (s, e) =>
        {
            if (ConfirmRestart())
                StartGameWithSeed(_currentDifficulty, _currentSeed);
        };

        return restartMenuItem;
    }

    private ToolStripMenuItem CreateViewMenu()
    {
        var viewMenu = new ToolStripMenuItem("Vista");

        viewMenu.DropDownItems.Add(
            CreateThemeMenuItem("Tema Claro", GameTheme.Light));

        viewMenu.DropDownItems.Add(
            CreateThemeMenuItem("Tema Oscuro", GameTheme.Dark));

        viewMenu.DropDownItems.Add(new ToolStripSeparator());

        _miShowHiddenCards = new ToolStripMenuItem("Mostrar cartas ocultas")
        {
            CheckOnClick = true,
            Checked = _showHiddenCards,
            ShortcutKeys = Keys.Control | Keys.O
        };
        _miShowHiddenCards.CheckedChanged += (s, e) =>
        {
            _showHiddenCards = _miShowHiddenCards.Checked;
            if (_gameTable != null && !_isAnimating)
            {
                RenderBoard();
            }
        };
        viewMenu.DropDownItems.Add(_miShowHiddenCards);

        _miPeekNextDeal = new ToolStripMenuItem("Espiar próxima repartida")
        {
            Checked = _showStockPreview,
            ShortcutKeys = Keys.Control | Keys.E
        };
        _miPeekNextDeal.Click += (s, e) => SetStockPreviewVisible(!_showStockPreview);
        viewMenu.DropDownItems.Add(_miPeekNextDeal);

        return viewMenu;
    }

    private ToolStripMenuItem CreateThemeMenuItem(
        string text,
        GameTheme theme)
    {
        return new ToolStripMenuItem(text, null, (s, e) => ApplyTheme(theme));
    }
    private void StartBrandNewGame(GameDifficulty difficulty)
    {
        // Generar una nueva semilla aleatoria basada en el reloj del sistema
        int newSeed = Environment.TickCount;
        StartGameWithSeed(difficulty, newSeed);
    }

    private void StartGameWithSeed(GameDifficulty difficulty, int seed)
    {
        _currentDifficulty = difficulty;
        _currentSeed = seed;

        // 1. Seleccionar la fábrica correcta según la dificultad
        IDeck deck = difficulty switch
        {
            GameDifficulty.Easy => SpiderDeckFactory.CreateOneSuit(),
            GameDifficulty.Medium => SpiderDeckFactory.CreateTwoSuits(),
            GameDifficulty.Personalizado => SpiderDeckFactory.CreatePersonalizado(),
            GameDifficulty.Hard => SpiderDeckFactory.CreateFourSuits(),
            _ => SpiderDeckFactory.CreateOneSuit()
        };

        // 2. Usar el shuffler con la semilla guardada para asegurar el mismo orden
        var shuffler = new RandomShuffler(seed);
        _dealer = new StandardDealer(deck, shuffler);

        _gameTable = new SpiderGameTable(_dealer);
        _gameTable.DealInitialBoard();
        _gameManager = new GameManager();

        // 3. Forzar detención de animaciones previas si el usuario reinició rápido
        _isAnimating = false;
        _isPaused = false;
        _showStockPreview = false;
        if (_miPeekNextDeal != null) _miPeekNextDeal.Checked = false;
        if (_pnlStockPreview != null) _pnlStockPreview.Visible = false;
        if (_pnlPauseOverlay != null) _pnlPauseOverlay.Visible = false;
        if (_btnPause != null)
        {
            _btnPause.Enabled = true;
            UpdatePauseButtonAppearance();
        }

        CalculateDimensions();
        RenderBoard();

        _elapsedSeconds = 0;
        UpdateTimeLabel();
        UpdateStatusBar();
        _gameTimer.Start();
    }
    private bool ConfirmRestart()
    {
        // Si el juego aún no ha cargado o ya se ganó, no hay progreso que perder
        if (_gameTable == null || _gameTable.IsGameWon || _gameManager.MoveCount == 0)
        {
            return true;
        }

        var result = MessageBox.Show(
            "¿Estás seguro que deseas reiniciar? Perderás tu progreso actual.",
            "Confirmar reinicio",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2 // El botón 'No' por defecto para evitar clics accidentales
        );

        return result == DialogResult.Yes;
    }
    private void InitializeStatusBar()
    {
        _statusStrip = new StatusStrip
        {
            Dock = DockStyle.Bottom,
            Visible = true,
            SizingGrip = false,
            ShowItemToolTips = true
        };
        _statusStrip.BackColor = Color.WhiteSmoke;

        _lblMoves = new ToolStripStatusLabel("Movimientos: 0");
        _lblMoves.Font = new Font("Segoe UI", 10, FontStyle.Bold);

        // Este control invisible actúa como un "resorte" para empujar el tiempo a la derecha
        var springLabel = new ToolStripStatusLabel { Spring = true };

        _lblTime = new ToolStripStatusLabel("Tiempo: 00:00");
        _lblTime.Font = new Font("Segoe UI", 10, FontStyle.Bold);

        _btnPause = new ToolStripButton("⏸ Pausa")
        {
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            Margin = new Padding(10, 1, 6, 1),
            ToolTipText = "Pausar o reanudar el reloj del juego (Tecla P)"
        };
        _btnPause.Click += (s, e) => TogglePause();

        _statusStrip.Items.Add(_lblMoves);
        _statusStrip.Items.Add(springLabel);
        _statusStrip.Items.Add(_lblTime);
        _statusStrip.Items.Add(new ToolStripSeparator());
        _statusStrip.Items.Add(_btnPause);

        this.Controls.Add(_statusStrip);

        // Configurar el reloj (1000 ms = 1 segundo)
        _gameTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _gameTimer.Tick += GameTimer_Tick;
        _statusStrip.BringToFront();
    }

    private void InitializePauseOverlay()
    {
        _pnlPauseOverlay = new Panel
        {
            Size = new Size(300, 130),
            BorderStyle = BorderStyle.FixedSingle,
            Visible = false
        };

        _lblPauseTitle = new Label
        {
            Text = "Juego en Pausa",
            AutoSize = false,
            Size = new Size(298, 45),
            Location = new Point(0, 18),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 14, FontStyle.Bold)
        };

        _btnOverlayResume = new Button
        {
            Text = "▶ Reanudar",
            Size = new Size(140, 38),
            Location = new Point(80, 72),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnOverlayResume.Click += (s, e) => TogglePause();

        _pnlPauseOverlay.Controls.Add(_lblPauseTitle);
        _pnlPauseOverlay.Controls.Add(_btnOverlayResume);
        this.Controls.Add(_pnlPauseOverlay);

        UpdatePauseOverlayTheme();
    }

    private void PositionPauseOverlay()
    {
        if (_pnlPauseOverlay == null) return;

        int x = Math.Max(0, (this.ClientSize.Width - _pnlPauseOverlay.Width) / 2);
        int y = Math.Max(0, (this.ClientSize.Height - _pnlPauseOverlay.Height) / 2);
        _pnlPauseOverlay.Location = new Point(x, y);
    }

    private void TogglePause()
    {
        if (_isAnimating || _draggedPbs.Count > 0 || _gameTable == null || _gameTable.IsGameWon)
            return;

        SetPaused(!_isPaused);
    }

    private void SetPaused(bool paused)
    {
        _isPaused = paused;

        if (_isPaused)
        {
            _gameTimer.Stop();
            ClearHoveredCards();

            if (_pnlStockPreview != null)
                _pnlStockPreview.Visible = false;

            if (_pbStock != null)
                _pbStock.Cursor = Cursors.Default;

            foreach (var pb in _pbToCard.Keys)
                pb.Cursor = Cursors.Default;

            PositionPauseOverlay();
            _pnlPauseOverlay.Visible = true;
            _pnlPauseOverlay.BringToFront();
        }
        else
        {
            _pnlPauseOverlay.Visible = false;

            if (_pbStock != null)
                _pbStock.Cursor = _gameTable.CardsLeftInStock > 0 ? Cursors.Hand : Cursors.Default;

            foreach (var kvp in _pbToCard)
                kvp.Key.Cursor = kvp.Value.IsFaceUp ? Cursors.Hand : Cursors.Default;

            RenderStockPreview();
            _gameTimer.Start();
        }

        UpdatePauseButtonAppearance();
        UpdateTimeLabel();
    }

    private void UpdatePauseButtonAppearance()
    {
        if (_btnPause == null) return;

        if (_isPaused)
        {
            _btnPause.Text = "▶ Reanudar";
            _btnPause.BackColor = Color.FromArgb(217, 119, 6);
            _btnPause.ForeColor = Color.White;
        }
        else
        {
            _btnPause.Text = "⏸ Pausa";
            _btnPause.BackColor = Color.Transparent;
            _btnPause.ForeColor = _lblTime?.ForeColor ?? Color.Black;
        }
    }

    private void UpdatePauseOverlayTheme()
    {
        if (_pnlPauseOverlay == null) return;

        bool isDark = _statusStrip != null && _statusStrip.BackColor.GetBrightness() < 0.5f;
        _pnlPauseOverlay.BackColor = isDark ? Color.FromArgb(35, 35, 35) : Color.WhiteSmoke;
        _lblPauseTitle.ForeColor = isDark ? Color.White : Color.Black;
        _btnOverlayResume.BackColor = Color.FromArgb(217, 119, 6);
        _btnOverlayResume.ForeColor = Color.White;
        _btnOverlayResume.FlatAppearance.BorderSize = 0;
    }

    private void UpdateTimeLabel()
    {
        TimeSpan time = TimeSpan.FromSeconds(_elapsedSeconds);
        _lblTime.Text = _isPaused
            ? $"Tiempo: {time:mm\\:ss} (Pausado)"
            : $"Tiempo: {time:mm\\:ss}";
    }

    private void GameTimer_Tick(object? sender, EventArgs e)
    {
        if (_gameTable == null || _gameTable.IsGameWon || _isPaused) return;

        _elapsedSeconds++;
        UpdateTimeLabel();
    }

    // Método de ayuda para sincronizar el texto con el motor
    private void UpdateStatusBar()
    {
        int moves = _gameManager?.MoveCount ?? 0;
        _lblMoves.Text = $"Movimientos: {moves}";        
    }
    private void ApplyTheme(GameTheme theme)
    {
        _currentTheme = theme;

        // Colores de fondo y texto
        this.BackColor = theme == GameTheme.Dark ? Color.FromArgb(40, 40, 40) : SystemColors.Control;
        _statusStrip.BackColor = theme == GameTheme.Dark ? Color.FromArgb(25, 25, 25) : Color.WhiteSmoke;
    
        Color textColor = theme == GameTheme.Dark ? Color.White : Color.Black;
        _lblMoves.ForeColor = textColor;
        _lblTime.ForeColor = textColor;
        UpdatePauseButtonAppearance();
        UpdatePauseOverlayTheme();

        if (_lblStockCount != null)
        {
            _lblStockCount.ForeColor = textColor;
        }

        // Fuerza el redibujado para actualizar las imágenes de las cartas
        if (_gameTable != null) RenderBoard();
    }

    private void InitializeStockPreview()
    {
        _uiToolTip = new ToolTip();

        _pnlStockPreview = new Panel
        {
            BorderStyle = BorderStyle.FixedSingle,
            Visible = false
        };
        _pnlStockPreview.MouseClick += StockPreview_MouseClick;

        _lblStockPreviewTitle = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        _lblStockPreviewTitle.MouseClick += StockPreview_MouseClick;

        _btnStockPreviewDeal = new Button
        {
            Text = "Repartir ahora",
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnStockPreviewDeal.FlatAppearance.BorderSize = 0;
        _btnStockPreviewDeal.Click += (s, e) => DealFromStock();

        _btnStockPreviewClose = new Button
        {
            Text = "✕",
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnStockPreviewClose.FlatAppearance.BorderSize = 0;
        _btnStockPreviewClose.Click += (s, e) => SetStockPreviewVisible(false);
        _uiToolTip.SetToolTip(_btnStockPreviewClose, "Cerrar vista previa (Esc / Ctrl+E / Clic derecho)");

        _pnlStockPreview.Controls.Add(_lblStockPreviewTitle);
        _pnlStockPreview.Controls.Add(_btnStockPreviewDeal);
        _pnlStockPreview.Controls.Add(_btnStockPreviewClose);
        this.Controls.Add(_pnlStockPreview);
    }

    private void StockPreview_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            SetStockPreviewVisible(false);
        }
    }

    private void SetStockPreviewVisible(bool visible)
    {
        if (visible && (_gameTable == null || _gameTable.CardsLeftInStock == 0 || _gameTable.IsGameWon || _isPaused || _isAnimating))
        {
            visible = false;
        }

        _showStockPreview = visible;

        if (_miPeekNextDeal != null)
        {
            _miPeekNextDeal.Checked = visible;
        }

        if (_gameTable != null && !_isAnimating)
        {
            RenderStockPreview();
        }
    }

    private void ClearStockPreviewCards()
    {
        if (_pnlStockPreview == null) return;

        foreach (var pb in _stockPreviewCardPbs)
        {
            _pnlStockPreview.Controls.Remove(pb);
            pb.Image?.Dispose();
            pb.Dispose();
        }
        _stockPreviewCardPbs.Clear();
    }

    private void RenderStockPreview()
    {
        if (_pnlStockPreview == null) return;

        bool hasCardsToPeek = _gameTable != null && _gameTable.CardsLeftInStock > 0 && !_gameTable.IsGameWon;
        if (_miPeekNextDeal != null)
        {
            _miPeekNextDeal.Enabled = hasCardsToPeek;
        }

        if (!hasCardsToPeek && _showStockPreview)
        {
            _showStockPreview = false;
            if (_miPeekNextDeal != null) _miPeekNextDeal.Checked = false;
        }

        if (!_showStockPreview || !hasCardsToPeek || _isPaused || _isAnimating)
        {
            _pnlStockPreview.Visible = false;
            return;
        }

        var nextCards = _gameTable!.PeekNextDeal();
        if (nextCards.Count == 0)
        {
            _pnlStockPreview.Visible = false;
            return;
        }

        int padX = 12;
        int panelLeft = Math.Max(4, BoardStartX - padX);
        int columnsRightEdge = BoardStartX + ((_gameTable.Columns.Count - 1) * ColumnSpacing) + CardWidth;
        int panelWidth = Math.Min(this.ClientSize.Width - panelLeft - 4, (columnsRightEdge - panelLeft) + padX);

        int headerHeight = 28;
        int topY = (MainMenuStrip?.Bottom ?? 24) + 4;
        int availableHeight = Math.Max(headerHeight + 44, BoardStartY - topY - 4);
        int previewCardHeight = Math.Min(CardHeight, availableHeight - headerHeight - 8);
        int previewCardWidth = Math.Max(28, (int)Math.Round(previewCardHeight * (CardWidth / (double)Math.Max(1, CardHeight))));
        int panelHeight = headerHeight + previewCardHeight + 10;

        _pnlStockPreview.Location = new Point(panelLeft, topY);
        _pnlStockPreview.Size = new Size(panelWidth, panelHeight);

        bool isDark = _currentTheme == GameTheme.Dark;
        _pnlStockPreview.BackColor = isDark ? Color.FromArgb(30, 35, 44) : Color.FromArgb(242, 246, 252);
        _lblStockPreviewTitle.ForeColor = isDark ? Color.White : Color.FromArgb(25, 30, 40);
        _btnStockPreviewDeal.BackColor = Color.FromArgb(37, 99, 235);
        _btnStockPreviewDeal.ForeColor = Color.White;
        _btnStockPreviewClose.BackColor = isDark ? Color.FromArgb(65, 70, 82) : Color.FromArgb(220, 226, 235);
        _btnStockPreviewClose.ForeColor = isDark ? Color.White : Color.FromArgb(30, 35, 45);

        _btnStockPreviewClose.Size = new Size(28, 22);
        _btnStockPreviewClose.Location = new Point(panelWidth - 34, 3);

        _btnStockPreviewDeal.Size = new Size(106, 22);
        _btnStockPreviewDeal.Location = new Point(_btnStockPreviewClose.Left - 112, 3);

        _lblStockPreviewTitle.Location = new Point(10, 3);
        _lblStockPreviewTitle.Size = new Size(Math.Max(80, _btnStockPreviewDeal.Left - 16), 22);
        _lblStockPreviewTitle.Text = $"👁 Próxima repartida ({nextCards.Count} cartas — quedan {_gameTable.CardsLeftInStock} en el mazo)";

        ClearStockPreviewCards();

        for (int i = 0; i < nextCards.Count; i++)
        {
            int colCenterX = BoardStartX + (i * ColumnSpacing) + (CardWidth / 2);
            int cardLeft = colCenterX - (previewCardWidth / 2) - panelLeft;

            var pb = new PictureBox
            {
                Width = previewCardWidth,
                Height = previewCardHeight,
                Left = cardLeft,
                Top = headerHeight + 2,
                SizeMode = PictureBoxSizeMode.StretchImage,
                Image = GetFaceUpCardImage(nextCards[i]),
                Cursor = Cursors.Default
            };
            pb.MouseClick += StockPreview_MouseClick;
            _uiToolTip.SetToolTip(pb, $"Columna {i + 1}");

            _pnlStockPreview.Controls.Add(pb);
            _stockPreviewCardPbs.Add(pb);
        }

        _pnlStockPreview.Visible = true;
        _pnlStockPreview.BringToFront();
    }
}
