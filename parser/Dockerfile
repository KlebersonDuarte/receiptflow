FROM python:3.14-slim-trixie@sha256:6d1ef73b35eb9aa9e2e268517bc82e2e8ec7a74dbac397b46c70b020331084d0
WORKDIR /app
RUN pip install --no-cache-dir --only-binary=:all: Pillow==13.0.0 pypdf==7.4.2 pypdfium2==5.16.1 \
    && mkdir /ipc && chown 10001:10001 /ipc
COPY *.py ./
USER 10001:10001
CMD ["python", "-I", "-B", "supervisor.py"]
