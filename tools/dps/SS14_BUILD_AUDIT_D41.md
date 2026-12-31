# D41. Расчёт урона и полнота публичного импорта SS14

## Что исправлено

- Свежий публичный импорт подключает готовые карточки Морозного шипа и Самонаводящейся ледяной стрелы. Сводные числа для навыков с неполной моделью получают отдельную подпись. Отклонения от предыдущих чисел объясняются выбором готовой карточки, переносом подтверждённых свойств, уточнением коэффициента либо известной несовместимостью оружия.
- Для Oathkeeper подтверждены два локальных ролла на трёх предметах в двух билдах. Импорт применяет 26–36 урона огнём и 13% скорости атаки оружия только там, где регулярные строки подтверждены. Extended Duration переносится в проверенных сочетаниях. [Oathkeeper](https://tlidb.com/en/Oathkeeper) · [Extended Duration](https://tlidb.com/en/Extended_Duration).
- В каждом варианте показаны справочные настройки цели из самого гайда. В исходной выборке это босс 85-го уровня, 50% снижения физического урона и 30% сопротивления огню, холоду, молнии и эрозии. Это параметры калькулятора, а в записи отсутствует доказательство их связи с авторским DPS, длительностью или фактическими попаданиями. Настройки не создают замер и не подменяют цель пользователя.

## Призывы

- Дух Ирис имеет раздельный расчёт Scattered Mud, контактов и взрывов Bleak Grass, первого и второго попаданий World of Thorns. При явной частоте 0 базовая атака исключается, поэтому её можно заменить усиленной. Withering Payback применяется к указанной доле попаданий. Доступны условие Stage 4 и уже активные слои уязвимости Bleak Grass.
- У Ирис Profound перенесены −8% длительности Frequent Quake и +30% урона Malady. Контрольная длительность усиления — 5,52 с. Базовый Scattered Mud на нейтральной цели — 487,5 DPS с этим роллом. Частота усиленных срабатываний определяется отдельно. Множители стоимости двух поддержек учитываются при расчёте резерва. [Withering Payback](https://tlidb.com/en/Withering_Payback) · [Bleak Grass](https://tlidb.com/en/Bleak_Grass) · [World of Thorns](https://tlidb.com/en/World_of_Thorns) · [Frequent Quake](https://tlidb.com/en/Summon_Erosion_Magus_Frequent_Quake_Magnificent) · [Malady](https://tlidb.com/en/Summon_Erosion_Magus_Malady_Noble).
- Module: Trog Mage импортируется как призыв. Rockfall идёт отдельной строкой. Публичный источник даёт коэффициент 34% и лимит призыва, но абсолютную базу и число попаданий по выбранной цели подтвердить не удалось. При введённых базе 100 и 1,25 попадания/с контроль равен 42,5 DPS. [Module: Trog Mage](https://tlidb.com/en/Module_Trog_Mage) · [Rockfall](https://tlidb.com/en/Rockfall).

## Условия вторичных попаданий

Копии и Лунный рассвет получили быстрый выбор подтверждённого случая, явного нуля или неизвестного сценария. Для Луча появились условные пресеты непрерывного канала с одним слоем на действие. Обычный пресет даёт 947,64 DPS, вариант с Immolate — 1 134,4 DPS при 70% перекрытии и без дополнительных бонусов. Подтверждённый ролл Селены +16% применяется один раз. При Supercharge упрощённый пресет не предсказывает частоту взрывов, но ручная частота остаётся доступной. [Обжигающий луч](https://tlidb.com/en/Scorching_Beam) · [Immolate](https://tlidb.com/en/Scorching_Beam_Immolate_Noble) · [Supercharge](https://tlidb.com/en/Scorching_Beam_Supercharge_Magnificent).

Билд Розы с Spectral Slash и двумя кинжалами сообщает об ограничении оружия. Сводка Whirlwind использует подтверждённый коэффициент обычного попадания, а строгий удар остаётся вне сводки. Для Icy Blade и Thunder Slash остаётся упрощённая оценка без распределения по оружию и вторичным механикам. [Spectral Slash](https://tlidb.com/en/Spectral_Slash) · [Whirlwind](https://tlidb.com/en/Whirlwind) · [Icy Blade](https://tlidb.com/en/Icy_Blade) · [Thunder Slash](https://tlidb.com/en/Thunder_Slash).

## Сверка 12 публичных вариантов

| Вариант | DPS автора | DPS игрока D40 → D41 | Дух Ирис D41 | Навыки | Обычные поддержки | Безопасный удар |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| [Рихан 2 · Frost Spike · Profound](https://tlicompendium.com/en/build-guides/frostspike-rehan-endgame-profound-guide-250b-dps?build=loadout_1791827619036_iawx6zsu0) | 250 000 000 000 | 4 527,38 (свод.) → 12 246,70 | — | 8/8 | 19/22 | 4 435 |
| [Рихан 2 · Frost Spike · T1–T7](https://tlicompendium.com/en/build-guides/rehan2-frost-spike-t1-t7-progressing-build?build=loadout_1791827100407_hsr9qjo3h) | — | 85,50 (свод.) → 341,98 | — | 7/7 | 10/10 | 1 573 |
| [Роза 2 · Fire Spectral Slash](https://tlicompendium.com/en/build-guides/early-t8?build=loadout_1791849142579_molgct35l) | 2 000 000 000 | 2 792,45 (свод.) → — | — | 3/9 | 12/22 | 2 528 |
| [Эрика 3 · Icy Blade](https://tlicompendium.com/en/build-guides/icy-e3?build=loadout_1792045654926_ejmbp7swh) | 5 000 000 000 000 | 3 032,23 (свод.) → 3 032,23 (свод.) | — | 4/9 | 9/25 | 5 244 |
| [Ирис 2 · Erosion Magus](https://tlicompendium.com/en/build-guides/iris2-erosion-magus-campaign-to-profound-s14?build=loadout_1790422432355_oelf6taqr) | 1 000 000 000 000 | — → — | 487,50 | 8/9 | 15/30 | 2 853 |
| [Юга 1 · Ice Lances](https://tlicompendium.com/en/build-guides/youga1-ice-lances-campaign-to-profound-s14?build=loadout_1790296758699_urqb4fsci) | 5 000 000 000 000 | 11 719,58 → 11 719,58 | — | 3/9 | 8/30 | 4 431 |
| [Сэйки · Homing Frost Bolt](https://tlicompendium.com/en/build-guides/sage-homing-frost-bolt-early-t8?build=loadout_1792332505291_owbxgcpyk) | — | — → 9 955,64 | — | 8/8 | 20/20 | 3 599 |
| [Эрика 1 · Thunder Slash](https://tlicompendium.com/en/build-guides/erika1-lifearmor-tslash?build=loadout_1793560348139_f5w41uxkh) | — | 5 051,55 (свод.) → 5 051,55 (свод.) | — | 5/9 | 12/28 | 2 592 |
| [Пин 2 · Moon’s Dawn](https://tlicompendium.com/en/build-guides/bing-2-moons-dawn?build=loadout_1792102884141_27kv4z17i) | — | 1 390,59 → 1 390,59 | — | 4/8 | 8/22 | 2 864 |
| [Селена 1 · Scorching Beam](https://tlicompendium.com/en/build-guides/crimsondead-selena-1-scorching-beam?build=loadout_1791915249814_am8uj0583) | — | 667,50 → 774,30 | — | 1/9 | 3/28 | 2 975 |
| [Рихан 1 · Whirlwind](https://tlicompendium.com/en/build-guides/spin-to-win-rehan-1?build=loadout_1792097473764_fnuo75fkq) | — | 11 969,80 (свод.) → 23 819,91 (свод.) | — | 3/8 | 9/20 | 3 114 |
| [Роза 2 · Frost Spike · Until T7](https://tlicompendium.com/en/build-guides/rosa-2-guide?build=loadout_1792046554058_0z9hdaiy3) | — | 171 (свод.) → 513,45 | — | 7/7 | 23/23 | 1 898 |

Перенесённые навыки во всех 12 вариантах — 60 → 61. Обычные поддержки — 138 → 148. Особые поддержки учитываются отдельно.

## Что ещё требует данных

- Публичные навыки, таланты и экипировка переносятся по подтверждённым соответствиям. Для остальных узлов талантов, воспоминаний, Судеб, особых поддержек и части роллов нужны точные исходные записи. Например, у всех 12 источников есть три выбранных воспоминания и четыре позиции деревьев, но открытые сводные таблицы используют числовые ID, а снимки гайдов — GUID.
- Игровое совпадение полного DPS требует измерения на одной цели с одинаковым интервалом и составом попаданий. Справочные настройки цели и авторский ориентир остаются в отчёте. Реальные частоты, эффекты Supercharge, сложные цепочки и абсолютная база Rockfall по имеющимся данным не устанавливаются.
- Проверка B1 на чистой Windows остаётся открытой. На текущей машине Windows Sandbox, Hyper-V и Virtual Machine Platform отключены. Стартовые атрибуты для всех героев по-прежнему требуют подтверждённого источника.

## Фактические проверки

После каждого блока прошла команда `native/build.ps1 -Test`, затем полная `native/build.ps1 -Rust -GameData -Test`. На готовом EXE независимо проверены уровни 1–20, старые отпечатки, пресеты, иммунитет, условные множители, отдельные отчёты и WPF-ввод с сохранением. Через HTTPS заново импортированы и открыты те же 12 вариантов. Безопасный удар и жизнь совпали с D40 у всех 12. Установка, локальное обновление 2.21 → 2.22, откат и удаление прошли в изолированных папках через `installer/build.ps1 -PackageDir .test/d41/installer-package -Test`. Совпали хеши 26 исходников в обеих копиях и хеш личной библиотеки до и после. Игра не запускалась. [Локальная сборка D41](../../dist/d41-ux-2.22/TorchBuild-2.22.exe).

Проверки этой версии вошли в выпуск [TorchBuild 2.22.1](https://github.com/AsuraMI233/TorchBuild/releases/tag/v2.22.1).
