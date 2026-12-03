<div align="center">

# Glass Notes

**Лёгкие стеклянные заметки для Windows.**

Полупрозрачные заметки, управление из трея и форматирование текста — в одном приложении.

[Скачать Glass Notes 1.0](https://github.com/iwannagethigher-web/Glass-Notes/blob/main/release/GlassNotes-1.0.exe?raw=true) · [Исходный код](https://github.com/iwannagethigher-web/Glass-Notes) · [Сообщить об ошибке](https://github.com/iwannagethigher-web/Glass-Notes/issues)

![Windows 10+](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![.NET Framework 4.8](https://img.shields.io/badge/.NET_Framework-4.8-512BD4)
![Лицензия MIT](https://img.shields.io/badge/License-MIT-green.svg)

</div>

## Скриншоты

### Непрозрачная заметка

<p align="center">
  <img src="assets/1.png" alt="Непрозрачная заметка Glass Notes" width="460">
</p>

### Полностью прозрачная заметка

<p align="center">
  <img src="assets/3.png" alt="Полностью прозрачная заметка Glass Notes" width="460">
</p>

### Настройки внешнего вида и текста

<p align="center">
  <img src="assets/2.png" alt="Настройки цвета, прозрачности и форматирования текста" width="460">
</p>

### Меню трея

<p align="center">
  <img src="assets/4.png" alt="Меню заметок в системном трее" width="460">
</p>

## Возможности

- Создание заметок и управление ими из системного трея
- Настройка цвета и прозрачности каждой заметки
- Форматирование выделенного текста или текста, который будет введён дальше
- Изменение размера и цвета текста, полужирное и курсивное начертание
- Переименование, скрытие и удаление заметок
- Автоматическое сохранение заметок в профиле Windows
- Компактный режим заметки с настройкой размера под себя

## Требования

Windows 10 или 11 и .NET Framework 4.8.

## Сборка из исходного кода

Откройте `GlassNotes.csproj` в Visual Studio на Windows и соберите проект. Приложение использует WPF и Windows Forms.

## Где хранятся заметки

Заметки автоматически сохраняются здесь:

```text
%LOCALAPPDATA%\GlassNotes\Data\notes.xml
```

Старый файл `notes.xml`, расположенный рядом с приложением, импортируется при запуске.

## Лицензия

Проект распространяется по лицензии [MIT](LICENSE).
