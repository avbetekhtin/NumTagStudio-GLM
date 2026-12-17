# NumTag Studio / «Номерок Мастер»

Windows-приложение для генерации номерков/бирок с векторным экспортом
(SVG, PDF, DXF, DWG*, AI, EPS) и заполнением из Excel/CSV.

*\* DWG — через лицензируемый конвертер ODA File Converter; без него — fallback в DXF.
AI — PDF-совместимый файл с расширением `.ai`.*

## Возможности

- **Редактор номерка**: прямоугольник, скруглённый прямоугольник, овал, круг,
  бирка со срезанными углами, пользовательский полигон; размеры в мм/дюймах, масштаб 1:1.
- **Отверстия**: круглое/овальное/щелевое; позиции сверху/слева/справа/произвольная;
  безопасная зона.
- **Текст**: системные TTF/OTF + пользовательские шрифты, автоподгонка,
  межбуквенный/межстрочный интервал, выравнивание.
- **Нумерация**: префикс/суффикс, ведущие нули, стартовый номер, шаг,
  сброс по листам; плейсхолдеры `{{number}}`, `{{row.Колонка}}`, `{{index}}`, `{{date}}`, `{{sheet}}`.
- **Данные**: XLSX (ClosedXML) и CSV (автоопределение разделителя),
  предпросмотр и валидация (пустые значения, отсутствующие колонки).
- **Раскладка**: A4/A3/A5/Letter/Custom, ориентация, поля, метки реза,
  расстояния X/Y, поворот 0/90/180/270° и произвольный угол, центрирование,
  проверка выхода за границы.
- **Слои**: CUT / ENGRAVE / HOLE / LOGO / TEXT с настраиваемыми цветами и именами.
- **Экспорт**: SVG (именованные группы-слои), PDF (QuestPDF, 1 лист = страница),
  DXF (netDxf, LWPOLYLINE), EPS (PostScript Level 2), AI (PDF-совместимый),
  DWG (ODA File Converter или fallback DXF).
- **Проект**: сохранение/загрузка `.ntag`, undo/redo, тёмная/светлая тема,
  русский/английский интерфейс, горячие клавиши, логи (NLog).

## Требования

- Windows 10/11 x64
- .NET 8 Desktop Runtime

## Сборка

```bash
# Сборка решения
dotnet build NumTagStudio.slnx -c Release

# Тесты
dotnet test NumTagStudio.slnx

# Публикация приложения
dotnet publish src/NumTag.App -c Release -r win-x64 --self-contained false -o publish

# Установщик (требуется Inno Setup 6)
iscc installer/installer.iss
```

## Структура решения

```
src/
  NumTag.Core/       — ядро: документ, геометрия, данные, раскладка, экспорт
  NumTag.App/        — WPF UI (MVVM), рендеринг SkiaSharp, экспорт PDF/AI
  NumTag.LicenseGen/ — CLI подписи лицензий (keygen / issue / verify)
tests/
  NumTag.Core.Tests/ — xUnit-тесты (28 шт.)
installer/           — Inno Setup
```

## Поддержка

- E-mail: support@numtag.example
- Логи: `%LOCALAPPDATA%\NumTagStudio\logs`
