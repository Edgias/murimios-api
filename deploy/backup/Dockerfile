# Backup and restore tooling: pg_dump/pg_restore 17 (matches the server), gpg for
# public-key encryption, rclone for S3-compatible upload to DigitalOcean Spaces.
FROM rclone/rclone:1.71 AS rclone

FROM postgres:17-bookworm
COPY --from=rclone /usr/local/bin/rclone /usr/local/bin/rclone
COPY murimios-backup.sh /usr/local/bin/murimios-backup
RUN chmod 0755 /usr/local/bin/murimios-backup
ENTRYPOINT ["/usr/local/bin/murimios-backup"]
CMD ["backup"]
