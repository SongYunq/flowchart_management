from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path


class PreviewHandler(SimpleHTTPRequestHandler):
    def send_head(self):
        del self.headers["If-Modified-Since"]
        return super().send_head()

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


if __name__ == "__main__":
    directory = Path(__file__).resolve().with_name("prototype")
    handler = partial(PreviewHandler, directory=directory)
    with ThreadingHTTPServer(("127.0.0.1", 8765), handler) as server:
        print("流程台预览：http://127.0.0.1:8765/", flush=True)
        server.serve_forever()
