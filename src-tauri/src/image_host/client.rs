use std::{io::Read, time::Duration};

use pinora_core::output::{suggested_name, OutputFormat};
use reqwest::{
    blocking::{
        multipart::{Form, Part},
        Client, Response,
    },
    header::{HeaderValue, COOKIE, LOCATION, RANGE, SET_COOKIE},
    redirect::Policy,
    StatusCode, Url,
};

pub(super) const MAX_PNG_BYTES: usize = 16 * 1024 * 1024;
const PNG_SIGNATURE: &[u8; 8] = b"\x89PNG\r\n\x1a\n";
const BAD_RECEIPT: &str = "MicroBin 未返回有效的附件链接。请在服务端确认上传结果。";

pub(super) fn base_url(value: &str) -> Result<Url, String> {
    let value = value.trim();
    let invalid = || "请输入 MicroBin 的 HTTPS 基础地址。".to_owned();
    if value.len() > 768 || value.chars().any(char::is_control) {
        return Err(invalid());
    }
    let mut url = Url::parse(value).map_err(|_| invalid())?;
    if url.scheme() != "https"
        || !url.has_host()
        || !url.username().is_empty()
        || url.password().is_some()
        || url.query().is_some()
        || url.fragment().is_some()
        || url.as_str().len() > 768
    {
        return Err(invalid());
    }
    let path = url.path().trim_end_matches('/');
    let path = path.strip_suffix("/upload").unwrap_or(path);
    url.set_path(&format!("{path}/"));
    Ok(url)
}

pub(super) fn copyable_link(value: &str) -> Option<Url> {
    if value.len() > 1024
        || value
            .chars()
            .any(|ch| ch.is_whitespace() || ch.is_control())
    {
        return None;
    }
    Url::parse(value).ok().filter(|url| {
        url.scheme() == "https"
            && url.has_host()
            && url.username().is_empty()
            && url.password().is_none()
            && url.query().is_none()
            && url.fragment().is_none()
    })
}

pub(super) fn validate_auth(username: &str, password: &str) -> Result<(), String> {
    if username.len() > 256 || username.contains(':') || username.chars().any(char::is_control) {
        return Err("MicroBin 管理员用户名无效。".into());
    }
    if password.len() > 2048
        || password.chars().any(char::is_control)
        || (!username.is_empty() && password.is_empty())
    {
        return Err("MicroBin 密码无效或缺失。".into());
    }
    Ok(())
}

pub(super) fn upload(
    base: &Url,
    username: &str,
    password: &str,
    png: Vec<u8>,
    timestamp: &str,
) -> Result<String, String> {
    validate_auth(username, password)?;
    if png.len() > MAX_PNG_BYTES {
        return Err("图片超过图床上传的 16 MiB 上限，请缩小截图范围。".into());
    }
    if !png.starts_with(PNG_SIGNATURE) {
        return Err("没有可上传的 PNG 图片。".into());
    }
    let client = Client::builder()
        .https_only(true)
        .redirect(Policy::none())
        .retry(reqwest::retry::never())
        .connect_timeout(Duration::from_secs(8))
        .timeout(Duration::from_secs(45))
        .user_agent("Pinora")
        .build()
        .map_err(|_| "无法初始化 MicroBin 连接。")?;
    upload_with(&client, base, username, password, png, timestamp)
}

fn upload_with(
    client: &Client,
    base: &Url,
    username: &str,
    password: &str,
    png: Vec<u8>,
    timestamp: &str,
) -> Result<String, String> {
    let filename = suggested_name(timestamp, OutputFormat::Png)?;
    let admin = if username.is_empty() {
        None
    } else {
        Some(admin_session(client, base, username, password)?)
    };

    let part = Part::bytes(png)
        .file_name(filename)
        .mime_str("image/png")
        .map_err(|_| "无法准备图床上传请求。")?;
    let mut form = Form::new()
        .text("privacy", "unlisted")
        .text("expiration", "1week")
        .text("burn_after", "0")
        .part("file", part);
    if admin.is_none() && !password.is_empty() {
        form = form.text("uploader_password", password.to_owned());
    }
    let mut request = client
        .post(base.join("upload").map_err(|_| BAD_RECEIPT)?)
        .multipart(form);
    if let Some(cookie) = &admin {
        request = request
            .basic_auth(username, Some(password))
            .header(COOKIE, cookie.clone());
    }
    let response = request
        .send()
        .map_err(|_| "未收到 MicroBin 的上传结果。请在服务端确认后再试。")?;
    let status = response.status();
    if status != StatusCode::FOUND && status != StatusCode::SEE_OTHER {
        return Err(match status.as_u16() {
            401 | 403 => "MicroBin 拒绝上传，请检查密码和附件权限。".into(),
            413 => "图片超过 MicroBin 的附件大小上限。".into(),
            _ => format!(
                "MicroBin 上传返回 HTTP {}，请在服务端确认结果。",
                status.as_u16()
            ),
        });
    }
    let location = response
        .headers()
        .get(LOCATION)
        .and_then(|value| value.to_str().ok())
        .ok_or(BAD_RECEIPT)?;
    let file = file_url(base, location)?;
    drop(response);

    // A redirect alone can represent a text-only paste when attachments are disabled.
    let mut download = client.get(file.clone()).header(RANGE, "bytes=0-7");
    if let Some(cookie) = admin {
        download = download
            .basic_auth(username, Some(password))
            .header(COOKIE, cookie);
    }
    let error = "MicroBin 返回了链接，但无法确认附件可用。请在服务端检查附件权限和上传结果。";
    let mut response = download.send().map_err(|_| error)?;
    let mut signature = [0; PNG_SIGNATURE.len()];
    if !response.status().is_success()
        || response.read_exact(&mut signature).is_err()
        || &signature != PNG_SIGNATURE
    {
        return Err(error.into());
    }
    Ok(file.into())
}

fn admin_session(
    client: &Client,
    base: &Url,
    username: &str,
    password: &str,
) -> Result<HeaderValue, String> {
    let error = "MicroBin 管理员认证失败，请检查用户名、密码和服务版本。";
    let response = client
        .post(base.join("admin/").map_err(|_| error)?)
        .basic_auth(username, Some(password))
        .multipart(
            Form::new()
                .text("username", username.to_owned())
                .text("password", password.to_owned()),
        )
        .send()
        .map_err(|_| error)?;
    admin_cookie(&response).ok_or_else(|| error.to_owned())
}

fn admin_cookie(response: &Response) -> Option<HeaderValue> {
    if !response.status().is_success() {
        return None;
    }
    response
        .headers()
        .get_all(SET_COOKIE)
        .iter()
        .filter_map(|value| value.to_str().ok())
        .filter_map(|value| value.split(';').next())
        .find_map(|pair| {
            let token = pair.strip_prefix("microbin_admin_session=")?;
            if token.is_empty()
                || token.len() > 4096
                || !token
                    .bytes()
                    .all(|byte| matches!(byte, 0x21 | 0x23..=0x2B | 0x2D..=0x3A | 0x3C..=0x5B | 0x5D..=0x7E))
            {
                return None;
            }
            let mut cookie = HeaderValue::from_str(pair).ok()?;
            cookie.set_sensitive(true);
            Some(cookie)
        })
}

fn file_url(base: &Url, location: &str) -> Result<Url, String> {
    if location.len() > 1024 || location.chars().any(char::is_control) {
        return Err(BAD_RECEIPT.into());
    }
    let page = base.join(location).map_err(|_| BAD_RECEIPT)?;
    if page.origin() != base.origin()
        || !page.username().is_empty()
        || page.password().is_some()
        || page.query().is_some()
        || page.fragment().is_some()
    {
        return Err(BAD_RECEIPT.into());
    }
    if page.path() == format!("{}incorrect", base.path()) {
        return Err("MicroBin 拒绝上传，请检查上传密码。".into());
    }
    let prefix = format!("{}upload/", base.path());
    let id = page.path().strip_prefix(&prefix).ok_or(BAD_RECEIPT)?;
    if id.is_empty()
        || id.len() > 128
        || !id
            .bytes()
            .all(|byte| byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'_'))
    {
        return Err(BAD_RECEIPT.into());
    }
    base.join(&format!("file/{id}"))
        .map_err(|_| BAD_RECEIPT.into())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{
        io::{BufRead, BufReader, Write},
        net::TcpListener,
        thread,
    };

    #[test]
    fn base_and_receipt_are_confined_to_the_configured_service() {
        let base = base_url(" https://microbin.test/share/upload/ ").unwrap();
        assert_eq!(base.as_str(), "https://microbin.test/share/");
        assert_eq!(
            base_url("https://upload").unwrap().as_str(),
            "https://upload/"
        );
        for valid in [
            "upload/abc-d_E1",
            "/share/upload/abc-d_E1",
            "https://microbin.test/share/upload/abc-d_E1",
        ] {
            assert_eq!(
                file_url(&base, valid).unwrap().as_str(),
                "https://microbin.test/share/file/abc-d_E1"
            );
        }
        for invalid in [
            "https://other.test/share/upload/abc",
            "http://microbin.test/share/upload/abc",
            "https://user:pass@microbin.test/share/upload/abc",
            "/upload/abc",
            "/share/upload/abc/def",
            "/share/upload/a%2Fb",
            "/share/upload/abc?key=secret",
            "/share/upload/abc#fragment",
        ] {
            assert_eq!(file_url(&base, invalid), Err(BAD_RECEIPT.into()));
        }
        for invalid in [
            "http://microbin.test",
            "https://microbin.test?secret=1",
            "https://microbin.test/#secret",
            "https://secret@microbin.test",
        ] {
            assert!(base_url(invalid).is_err(), "{invalid}");
        }
        assert!(copyable_link("https://microbin.test/share/file/abc").is_some());
        assert!(copyable_link("https://user:pass@microbin.test/file/abc").is_none());
        assert_eq!(
            copyable_link("https://microbin.test/>)").unwrap().as_str(),
            "https://microbin.test/%3E)",
        );
        assert!(validate_auth("", "").is_ok());
        assert!(validate_auth("", "fixture").is_ok());
        assert!(validate_auth("fixture", "").is_err());
        assert!(validate_auth("user:password", "fixture").is_err());
    }

    #[test]
    fn admin_upload_sends_one_unlisted_png_and_verifies_the_attachment() {
        let png = include_bytes!("../remote_ocr/model-test.png");
        let server = TcpListener::bind(("127.0.0.1", 0)).unwrap();
        let base = Url::parse(&format!("http://{}/share/", server.local_addr().unwrap())).unwrap();
        let fixture = thread::spawn(move || {
            for (route, reply) in [
                (
                    "POST /share/admin/",
                    "200 OK\r\nSet-Cookie: microbin_admin_session=fixture-cookie; Path=/; HttpOnly\r\nContent-Length: 0",
                ),
                (
                    "POST /share/upload",
                    "302 Found\r\nLocation: /share/upload/cat-dog\r\nContent-Length: 0",
                ),
                (
                    "GET /share/file/cat-dog",
                    "206 Partial Content\r\nContent-Length: 8",
                ),
            ] {
                let (mut stream, _) = server.accept().unwrap();
                stream.set_read_timeout(Some(Duration::from_secs(5))).unwrap();
                let mut reader = BufReader::new(&mut stream);
                let mut headers = String::new();
                while !headers.ends_with("\r\n\r\n") {
                    assert_ne!(reader.read_line(&mut headers).unwrap(), 0);
                }
                assert!(headers.starts_with(route), "{headers}");
                let headers = headers.to_ascii_lowercase();
                let length = headers.lines().find_map(|line| {
                    line.strip_prefix("content-length: ")
                        .map(|value| value.parse::<usize>().unwrap())
                });
                let mut body = vec![0; length.unwrap_or(0)];
                reader.read_exact(&mut body).unwrap();
                assert!(headers.contains("authorization: basic "));
                if route.starts_with("POST /share/admin/") {
                    assert!(body.windows(14).any(|bytes| bytes == b"fixture-secret"));
                } else {
                    assert!(headers.contains("cookie: microbin_admin_session=fixture-cookie"));
                }
                if route.starts_with("POST /share/upload") {
                    let filename = b"filename=\"Pinora_20261127090405.png\"";
                    assert!(body.windows(filename.len()).any(|bytes| bytes == filename));
                    assert!(body.windows(png.len()).any(|bytes| bytes == png));
                    assert!(body.windows(8).any(|bytes| bytes == b"unlisted"));
                    assert!(!body.windows(14).any(|bytes| bytes == b"fixture-secret"));
                }
                if route.starts_with("GET ") {
                    assert!(headers.contains("range: bytes=0-7"));
                }
                write!(stream, "HTTP/1.1 {reply}\r\nConnection: close\r\n\r\n").unwrap();
                if route.starts_with("GET ") {
                    stream.write_all(PNG_SIGNATURE).unwrap();
                }
            }
        });
        let client = Client::builder()
            .no_proxy()
            .redirect(Policy::none())
            .timeout(Duration::from_secs(5))
            .build()
            .unwrap();
        assert_eq!(
            upload_with(
                &client,
                &base,
                "fixture-user",
                "fixture-secret",
                png.to_vec(),
                "20261127090405",
            )
            .unwrap(),
            base.join("file/cat-dog").unwrap().as_str()
        );
        fixture.join().unwrap();
    }
}
