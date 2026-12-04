# WebGL на сервере

Nginx обслуживает WebGL на порту 8090. Таймер systemd каждые пять минут проверяет выпуски [публичного репозитория](https://github.com/TSAR-it/FLEET-PROTOCOL-PUBLIC/releases), включая предварительные версии. Для выкладки загрузите в выпуск архив `FLEET-PROTOCOL-<версия>-WebGL.zip` с `index.html` и каталогом `Build` в корне. Скрипт проверяет SHA-256 из GitHub, распаковывает архив и обновляет главную страницу. URL страницы игры остаётся постоянным для сохранений Unity, а ресурсы берутся из каталога конкретной версии. Ссылки на предыдущие сборки продолжают работать.

Скопируйте `update.py` и `nginx.conf` в `~/webgl/` под пользователем `fleet-protocol`, а три файла systemd в `~/.config/systemd/user/`. Создайте `~/webgl/public` перед запуском. Выполните в пользовательской сессии сервиса:

```sh
systemctl --user daemon-reload
systemctl --user enable --now fleet-webgl.service fleet-webgl-update.timer
systemctl --user start fleet-webgl-update.service
```

Метаданные текущей сборки доступны по `/version.json`. Ошибки загрузки видны в `journalctl --user -u fleet-webgl-update.service`. Размер архива ограничен 512 МиБ, размер распаковки ограничен 2 ГиБ. Предыдущие сборки хранятся в `~/webgl/public/versions`.
