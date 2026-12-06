"""Entry point of tower-connector.pyz : the archive holds the tower_connector package and websockets."""

import sys

from tower_connector.cli import main

if __name__ == "__main__":
    sys.exit(main())
