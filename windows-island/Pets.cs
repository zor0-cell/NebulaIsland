using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NebulaIsland
{
    // Several pets with their own look and character. They talk now and then: the phrase shows right in the island.
    public partial class IslandWindow
    {
        public static readonly (string id, string name, string who)[] PetKinds =
        {
            ("cloud", "Кнопа", "нежное облачко, всех любит"),
            ("cat", "Уголёк", "чёрный кот, язвит, но любит"),
            ("fox", "Рыжик", "лисёнок, любопытный и шустрый"),
            ("penguin", "Пинг", "пингвин-философ, обожает холод"),
            ("robot", "Бип", "робот, говорит по-машинному"),
            ("dog", "Бублик", "пёс, ленивый и вечно голодный"),
        };
        string PetKind => PetKinds.Any(k => k.id == S.PetKind) ? S.PetKind : "cloud";
        string PetName => !string.IsNullOrWhiteSpace(S.PetName) && S.PetName != "Кнопа" ? S.PetName : PetKinds.First(k => k.id == PetKind).name;
        double petEyeLX = 6.5, petEyeRX = 12.5, petEyeY = 9;

        static SolidColorBrush B(byte r, byte g, byte b, byte a = 255) => new SolidColorBrush(Color.FromArgb(a, r, g, b));
        static Path Lid(double x, double y, Brush ink)
        {
            var fig = new PathFigure { StartPoint = new Point(x - .5, y + 1.5) };
            fig.Segments.Add(new QuadraticBezierSegment(new Point(x + 1.5, y + 3.3), new Point(x + 3.5, y + 1.5), true));
            var g = new PathGeometry(); g.Figures.Add(fig);
            return new Path { Data = g, Stroke = ink, StrokeThickness = 1.1, Visibility = Visibility.Collapsed };
        }
        static void Put(Canvas c, UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        static Polygon Poly(Brush fill, params double[] xy) { var p = new PointCollection(); for (int i = 0; i < xy.Length; i += 2) p.Add(new Point(xy[i], xy[i + 1])); return new Polygon { Points = p, Fill = fill }; }

        void BuildPetBody(Canvas body)
        {
            var ink = B(30, 26, 44); Brush eye = ink;
            double ex1 = 6.5, ex2 = 12.5, ey = 9, hatX = 11, hatY = 3; Brush scarfAt = null; double scarfY = 15;
            switch (PetKind)
            {
                case "cat":
                {
                    var fur = B(48, 46, 58);
                    body.Children.Add(new Path { Data = Geometry.Parse("M20,15 C26,14 25,6 22,5"), Stroke = fur, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    body.Children.Add(Poly(fur, 2, 8, 3, 0, 9, 5)); body.Children.Add(Poly(fur, 12, 5, 18, 0, 19, 8));
                    body.Children.Add(Poly(B(255, 150, 180), 3.6, 6, 4, 2, 7, 5)); body.Children.Add(Poly(B(255, 150, 180), 14, 5, 17, 2, 17.5, 6));
                    Put(body, new Ellipse { Width = 20, Height = 14, Fill = fur }, 0.5, 4.5);
                    eye = B(150, 230, 90);
                    var w = B(220, 220, 230, 160);
                    foreach (var (x1, y1, x2, y2) in new[] { (2.0, 13.0, -3.0, 12.0), (2.0, 14.0, -3.0, 15.0), (19.0, 13.0, 24.0, 12.0), (19.0, 14.0, 24.0, 15.0) })
                        body.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = w, StrokeThickness = .6 });
                    Put(body, new Ellipse { Width = 2, Height = 1.5, Fill = B(255, 150, 180) }, 9.5, 12.6);
                    ex1 = 5.5; ex2 = 12; ey = 8.5; hatY = 2.5; hatX = 10.5; break;
                }
                case "fox":
                {
                    var fur = B(240, 128, 48);
                    body.Children.Add(Poly(fur, 1, 8, 2, -1, 8, 5)); body.Children.Add(Poly(fur, 14, 5, 20, -1, 21, 8));
                    body.Children.Add(Poly(B(60, 30, 20), 1.6, 2, 2, -1, 3.8, 1)); body.Children.Add(Poly(B(60, 30, 20), 18.2, 1, 20, -1, 20.4, 2));
                    Put(body, new Ellipse { Width = 22, Height = 15, Fill = fur }, 0, 4);
                    body.Children.Add(Poly(B(255, 246, 235), 1, 12, 11, 19.5, 21, 12, 15, 10, 11, 13, 7, 10));
                    Put(body, new Ellipse { Width = 2.6, Height = 2, Fill = ink }, 9.7, 13.2);
                    ex1 = 5.5; ex2 = 13.5; ey = 8.5; hatY = 3; break;
                }
                case "penguin":
                {
                    var fur = B(32, 40, 62);
                    Put(body, new Ellipse { Width = 18, Height = 19.5, Fill = fur }, 2, 0.5);
                    Put(body, new Ellipse { Width = 12, Height = 13, Fill = B(245, 245, 250) }, 5, 6);
                    Put(body, new Ellipse { Width = 4, Height = 7, Fill = fur, RenderTransform = new RotateTransform(25) }, 0.5, 8);
                    Put(body, new Ellipse { Width = 4, Height = 7, Fill = fur, RenderTransform = new RotateTransform(-25) }, 18.5, 9.5);
                    body.Children.Add(Poly(B(255, 160, 40), 9, 11.5, 13, 11.5, 11, 14));
                    Put(body, new Ellipse { Width = 5, Height = 2, Fill = B(255, 160, 40) }, 4.5, 18.5); Put(body, new Ellipse { Width = 5, Height = 2, Fill = B(255, 160, 40) }, 12.5, 18.5);
                    ex1 = 7; ex2 = 12; ey = 7.5; hatY = 1.5; scarfY = 14.5; break;
                }
                case "robot":
                {
                    var m = B(170, 180, 200);
                    body.Children.Add(new Line { X1 = 11, Y1 = 3, X2 = 11, Y2 = -1, Stroke = m, StrokeThickness = 1.2 });
                    var tip = new Ellipse { Width = 3, Height = 3, Fill = B(255, 80, 80), Tag = "blink" }; Put(body, tip, 9.5, -2.5);
                    Put(body, new Rectangle { Width = 20, Height = 15, RadiusX = 4, RadiusY = 4, Fill = m }, 1, 3);
                    Put(body, new Rectangle { Width = 16, Height = 8, RadiusX = 2.5, RadiusY = 2.5, Fill = B(20, 30, 45) }, 3, 6);
                    Put(body, new Rectangle { Width = 2, Height = 4, Fill = B(120, 130, 150) }, -1, 8); Put(body, new Rectangle { Width = 2, Height = 4, Fill = B(120, 130, 150) }, 21, 8);
                    Put(body, new Rectangle { Width = 8, Height = 1.2, Fill = B(80, 230, 255, 180) }, 7, 15.5);
                    eye = B(80, 230, 255); ex1 = 6; ex2 = 13; ey = 8; hatY = 3; scarfY = 17; break;
                }
                case "dog":
                {
                    var fur = B(226, 186, 132);
                    Put(body, new Ellipse { Width = 22, Height = 15, Fill = fur }, 0, 4);
                    Put(body, new Ellipse { Width = 6, Height = 10, Fill = B(150, 100, 60), RenderTransform = new RotateTransform(15) }, -1.5, 3);
                    Put(body, new Ellipse { Width = 6, Height = 10, Fill = B(150, 100, 60), RenderTransform = new RotateTransform(-15) }, 17.5, 4.5);
                    Put(body, new Ellipse { Width = 9, Height = 6, Fill = B(250, 232, 205) }, 6.5, 11);
                    Put(body, new Ellipse { Width = 3.2, Height = 2.4, Fill = ink }, 9.4, 11.3);
                    Put(body, new Ellipse { Width = 2.4, Height = 3, Fill = B(255, 110, 130) }, 9.8, 15.2);
                    ex1 = 6; ex2 = 13; ey = 8; hatY = 3.5; break;
                }
                default:
                {
                    var fur = B(246, 241, 255);
                    body.Children.Add(Poly(fur, 3, 7, 5, 0, 9, 5)); body.Children.Add(Poly(fur, 13, 5, 17, 0, 19, 7));
                    Put(body, new Ellipse { Width = 22, Height = 15, Fill = fur }, 0, 4);
                    var cheek = B(255, 140, 170, 150);
                    Put(body, new Ellipse { Width = 4, Height = 2.5, Fill = cheek }, 2.5, 12.5); Put(body, new Ellipse { Width = 4, Height = 2.5, Fill = cheek }, 15.5, 12.5);
                    break;
                }
            }
            petEyeLX = ex1; petEyeRX = ex2; petEyeY = ey;
            petEyeL = new Ellipse { Width = 3, Height = 3.4, Fill = eye }; Put(body, petEyeL, ex1, ey);
            petEyeR = new Ellipse { Width = 3, Height = 3.4, Fill = eye }; Put(body, petEyeR, ex2, ey);
            petLidL = Lid(ex1, ey, eye); petLidR = Lid(ex2, ey, eye); body.Children.Add(petLidL); body.Children.Add(petLidR);

            if (S.NewYear) // New Year outfit: Santa hat and a scarf
            {
                var red = B(220, 35, 45);
                body.Children.Add(new Path { Data = new PathGeometry(new[] { new PathFigure(new Point(hatX - 6, hatY + 1), new PathSegment[] { new LineSegment(new Point(hatX + 6, hatY + 1), true), new QuadraticBezierSegment(new Point(hatX + 4, hatY - 6), new Point(hatX + 10, hatY - 5), true) }, true) }), Fill = red });
                Put(body, new Rectangle { Width = 13, Height = 2.6, RadiusX = 1.3, RadiusY = 1.3, Fill = Brushes.White }, hatX - 6.5, hatY);
                Put(body, new Ellipse { Width = 3, Height = 3, Fill = Brushes.White }, hatX + 8.5, hatY - 6.5);
                Put(body, new Rectangle { Width = 14, Height = 2.4, RadiusX = 1.2, RadiusY = 1.2, Fill = B(40, 170, 90) }, 4, scarfY);
                Put(body, new Rectangle { Width = 2.4, Height = 5, RadiusX = 1, RadiusY = 1, Fill = B(40, 170, 90) }, 14, scarfY + 1);
            }
        }

        // ================= talking =================
        string petSpeech; DateTime petSpeechUntil, nextChat = DateTime.Now.AddMinutes(1.5), workSince = DateTime.Now, lastWorkTalk = DateTime.Now;
        bool petJustWoke; string petLastTrack; DispatcherTimer petTalkTimer;

        static readonly Dictionary<string, Dictionary<string, string[]>> Phrases = new()
        {
            ["cloud"] = new()
            {
                ["wake"] = new[] { "О, ты вернулся! Я скучала ☁", "Привет-привет! Я тут немножко поспала", "Ура, ты пришёл!" },
                ["idle"] = new[] { "Ты сегодня молодец 💜", "Не забудь попить водички", "Я просто посижу рядышком", "Обнимашки? ☁", "Ты лучший, правда" },
                ["music"] = new[] { "«{title}» — обожаю эту!", "Танцуем под {artist}! ♪", "Ой, какая песенка красивая" },
                ["morning"] = new[] { "Доброе утро, солнышко ☀", "Утро! Завтракал уже?" },
                ["night"] = new[] { "Уже {time}… пора баиньки 🌙", "Глазки слипаются… может, спать?" },
                ["newyear"] = new[] { "Снежок! Можно я слеплю снеговика? ☃", "Скоро Новый год, загадаем желание? 🎄", "Мне идёт шапочка Деда Мороза?" },
                ["work"] = new[] { "Ты уже {hours} ч без перерыва. Отдохни чуть-чуть 💜", "Давай потянемся? Вот так ☁" },
                ["claude"] = new[] { "Claude устал на {pct}%… побереги его" },
            },
            ["cat"] = new()
            {
                ["wake"] = new[] { "А, это ты. Ну, привет", "Разбудил. Спасибо. Очень.", "Мур. Где был?" },
                ["idle"] = new[] { "Я бы сейчас что-нибудь уронил со стола", "Корм сам себя не насыплет", "Не смотри на меня так", "Я тут главный, если что", "Мур… то есть, работай давай" },
                ["music"] = new[] { "«{title}»? Ну… сойдёт", "Опять {artist}? Ладно, мур", "Под это даже хвостом махать не стыдно" },
                ["morning"] = new[] { "Утро. Где мой завтрак?", "Ты встал. Значит, корми" },
                ["night"] = new[] { "{time}. Даже я уже сплю. Почти", "Ночь — время котов. Тебе — спать" },
                ["newyear"] = new[] { "Ёлку уронить можно? Это традиция", "Мишура — лучшая еда. Шучу. Нет", "Шапка колется. Но я красивый" },
                ["work"] = new[] { "{hours} ч работаешь. Даже я столько не сплю", "Перерыв. Погладь кота. Это приказ" },
                ["claude"] = new[] { "Твой Claude на {pct}%. Лимиты — как миска: пустеют" },
            },
            ["fox"] = new()
            {
                ["wake"] = new[] { "О! Ты тут! Что делаем?!", "Я проснулся! Побежали!", "Йо! Есть новости?" },
                ["idle"] = new[] { "А что это за кнопка? А эта?", "Давай что-нибудь новое попробуем!", "Я нашёл интересный файл… шучу 🦊", "Ты знал, что лисы слышат мышь под снегом?" },
                ["music"] = new[] { "«{title}»! Качает! 🦊", "{artist} — огонь, ещё громче!", "Танцую хвостом!" },
                ["morning"] = new[] { "Утро! Новый день — новые приключения!", "Подъём! Столько дел!" },
                ["night"] = new[] { "{time}, а я ещё полон сил! Но ты отдохни", "Ночью лисы охотятся. А люди — спят" },
                ["newyear"] = new[] { "Снег! Нырнём в сугроб? ❄", "Сколько подарков! Можно я открою?", "Санта пролетал? Я видел!" },
                ["work"] = new[] { "{hours} ч за компом! Пробежка? Хотя бы до кухни!", "Разомнись, а то хвост затечёт!" },
                ["claude"] = new[] { "У Claude {pct}%! Быстро тратим, хе-хе" },
            },
            ["penguin"] = new()
            {
                ["wake"] = new[] { "Ты вернулся. Как и прилив", "Приветствую. Лёд всё ещё крепок" },
                ["idle"] = new[] { "Холод бодрит мысли", "Иногда нужно просто постоять. Как пингвин", "Всё проходит. Даже лето", "Спешка — для чаек" },
                ["music"] = new[] { "«{title}». Глубоко, как океан", "{artist}… музыка для льдин", "Даже пингвины иногда танцуют" },
                ["morning"] = new[] { "Утро. Хорошее время подумать", "Новый день — новая льдина" },
                ["night"] = new[] { "{time}. Звёзды над Антарктидой. Иди спать", "Ночь длинная. Как полярная. Спи" },
                ["newyear"] = new[] { "Наконец-то нормальная погода ❄", "Снег — лучший подарок", "Снеговик — мой родственник?" },
                ["work"] = new[] { "{hours} ч работы. Даже айсберг тает. Отдохни", "Пауза — тоже часть пути" },
                ["claude"] = new[] { "Лимит Claude: {pct}%. Всё конечно, кроме льда" },
            },
            ["robot"] = new()
            {
                ["wake"] = new[] { "СИСТЕМА ЗАПУЩЕНА. ПРИВЕТ, ЧЕЛОВЕК", "Бип-буп. Пользователь обнаружен" },
                ["idle"] = new[] { "Анализ… ты продуктивен на 87%", "Бип. Всё работает штатно", "Обновляю радость… готово", "Ошибка 404: скука не найдена" },
                ["music"] = new[] { "Аудиопоток «{title}» одобрен", "Частоты {artist} оптимальны. Бип!", "Включаю режим танца… бип-буп" },
                ["morning"] = new[] { "ДОБРОЕ УТРО. Кофе.exe запущен?", "Утренняя загрузка завершена" },
                ["night"] = new[] { "Время {time}. Рекомендую спящий режим", "Батарея человека разряжена. Спать" },
                ["newyear"] = new[] { "Модуль праздника активирован 🎄", "Снег: 1000 частиц/сек. Красиво", "Новый год через… считаю…" },
                ["work"] = new[] { "Аптайм {hours} ч. Требуется перезагрузка человека", "Перегрев! Сделай перерыв" },
                ["claude"] = new[] { "Ресурс Claude: {pct}%. Экономь токены" },
            },
            ["dog"] = new()
            {
                ["wake"] = new[] { "Гав! Ты пришёл! А есть вкусненькое?", "Ура! Хозяин! Ой, то есть привет" },
                ["idle"] = new[] { "Пойдём гулять?..", "Я бы сейчас съел котлетку", "Можно я тут полежу? Я уже лежу", "Ты хороший. Гав" },
                ["music"] = new[] { "«{title}» — гав, нравится!", "Под {artist} хорошо лежится", "Виляю хвостом в такт!" },
                ["morning"] = new[] { "Утро! Время завтрака! И гулять!", "Гав! Солнышко!" },
                ["night"] = new[] { "{time}… давай спать, я уже лёг", "Ночь. Миска пустая. Спокойной ночи" },
                ["newyear"] = new[] { "Снег! Можно в нём поваляться?", "Мандаринки пахнут! Дашь?", "Мне шапка — я Дед Мороз!" },
                ["work"] = new[] { "Ты {hours} ч сидишь. Пойдём гулять!", "Перерыв! Поиграем в мячик?" },
                ["claude"] = new[] { "Claude на {pct}%… ему тоже нужна косточка" },
            },
        };

        void StartPetTalk()
        {
            petTalkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            petTalkTimer.Tick += (s, e) => PetThink();
            petTalkTimer.Start();
        }

        void PetThink()
        {
            var now = DateTime.Now;
            if (petSpeech != null && now > petSpeechUntil) { petSpeech = null; UpdateMini(true); }
            if (IdleSeconds() > 300) workSince = now;
            if (!S.Pet || !S.PetTalk || petSpeech != null || opened || bannerOn) return;
            if (petJustWoke) { petJustWoke = false; PetSay("wake"); return; }
            if (media.State.Has && media.State.Playing && !string.IsNullOrEmpty(media.State.Title) && media.State.Title != petLastTrack)
            {
                petLastTrack = media.State.Title;
                if (Random.Shared.NextDouble() < 0.3) { PetSay("music"); return; }
            }
            if ((now - workSince).TotalHours >= 2 && (now - lastWorkTalk).TotalMinutes > 40) { lastWorkTalk = now; PetSay("work"); return; }
            if (now < nextChat || petState == "sleep") return;
            var (lo, hi) = S.PetChatty switch { "rare" => (10.0, 20.0), "often" => (1.5, 3.5), _ => (4.0, 9.0) };
            nextChat = now.AddMinutes(lo + Random.Shared.NextDouble() * (hi - lo));
            var ctx = new List<string> { "idle", "idle" };
            if (now.Hour >= 6 && now.Hour < 11) ctx.Add("morning");
            if (now.Hour >= 23 || now.Hour < 5) { ctx.Add("night"); ctx.Add("night"); }
            if (S.NewYear || now.Month == 12 || (now.Month == 1 && now.Day < 8)) { ctx.Add("newyear"); ctx.Add("newyear"); }
            if (media.State.Has && media.State.Playing) ctx.Add("music");
            if (cu5.Has && cu5.Pct >= 75) ctx.Add("claude");
            PetSay(ctx[Random.Shared.Next(ctx.Count)]);
        }

        void PetSay(string ctx)
        {
            if (!Phrases.TryGetValue(PetKind, out var set) || !set.TryGetValue(ctx, out var list)) return;
            var text = list[Random.Shared.Next(list.Length)]
                .Replace("{title}", Short(media.State.Title, 24)).Replace("{artist}", Short(media.State.Artist, 18))
                .Replace("{time}", DateTime.Now.ToString("HH:mm")).Replace("{hours}", ((int)(DateTime.Now - workSince).TotalHours).ToString())
                .Replace("{pct}", Math.Round(cu5.Pct).ToString());
            petSpeech = text; petSpeechUntil = DateTime.Now.AddSeconds(Math.Clamp(text.Length * 0.09, 4.5, 8));
            UpdateMini(true);
        }
        static string Short(string s, int n) => string.IsNullOrEmpty(s) ? "эта песня" : s.Length > n ? s[..n] + "…" : s;
        double SpeechWidth() => petSpeech == null ? 0 : 70 + petSpeech.Length * 6.6;
    }
}
