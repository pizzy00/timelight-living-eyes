@echo off
cd /d "%~dp0"
start "" http://127.0.0.1:8791/
python serve_preview.py 8791
