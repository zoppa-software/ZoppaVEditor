# Repository Guidelines

## Project Structure

This workspace starts with this guide. As the project takes shape, document where contributors can find the application entry points, tests, and assets. Follow the directory layout of the project's chosen tooling when adding the first modules. Keep generated output and machine-specific files out of version control once Git is initialized.

## Build, Test, and Development

When introducing a build tool or runtime, document the prerequisites and the exact commands contributors can run from the workspace root to install dependencies, start the project, and run checks. Use the project's own scripts or configuration so contributors and CI can run the same commands.

## Coding Style & Testing

Follow the indentation and naming conventions established by the first source files. If the project adopts a formatter or linter, commit its configuration and document the command for running it. When introducing tests, document the test runner, where tests live, and how files are named. Add focused regression tests for bug fixes once a test suite exists.

## Commits & Pull Requests

Use a short, action-oriented commit subject. In pull requests, explain what changed and how you verified it. Link a related issue when available and include screenshots for visible interface changes.
