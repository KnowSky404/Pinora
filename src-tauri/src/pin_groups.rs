use serde::{Deserialize, Serialize};
use tauri::{Manager, WebviewWindow};

const MAX_GROUPS: usize = 32;
const MAX_TITLE_UNITS: usize = 40;

pub(crate) struct PinGroups {
    current_id: u32,
    titles: Vec<String>,
}

impl Default for PinGroups {
    fn default() -> Self {
        Self {
            current_id: 0,
            titles: vec!["默认分组".into()],
        }
    }
}

impl PinGroups {
    pub(crate) fn current_id(&self) -> u32 {
        self.current_id
    }

    pub(crate) fn snapshot(&self) -> PinGroupSnapshot {
        PinGroupSnapshot {
            current_id: self.current_id,
            groups: self
                .titles
                .iter()
                .enumerate()
                .map(|(id, title)| PinGroupSummary {
                    id: id as u32,
                    title: title.clone(),
                })
                .collect(),
        }
    }

    pub(crate) fn create(&mut self, title: String) -> Result<PinGroupSnapshot, String> {
        let trimmed = title.trim();
        if trimmed.is_empty()
            || trimmed.encode_utf16().take(MAX_TITLE_UNITS + 1).count() > MAX_TITLE_UNITS
            || title.chars().any(char::is_control)
        {
            return Err("分组名称须为 1 到 40 个 UTF-16 代码单元，且不能包含控制字符。".into());
        }
        if self.titles.iter().any(|title| title == trimmed) {
            return Err("已存在同名的贴图分组。".into());
        }
        if self.titles.len() >= MAX_GROUPS {
            return Err("最多可创建 32 个贴图分组（含默认分组）。".into());
        }
        self.titles.push(trimmed.to_owned());
        Ok(self.snapshot())
    }

    pub(crate) fn contains(&self, id: u32) -> bool {
        id < self.titles.len() as u32
    }

    pub(crate) fn select(&mut self, id: u32) -> Result<(), String> {
        if !self.contains(id) {
            return Err("找不到该贴图分组。".into());
        }
        self.current_id = id;
        Ok(())
    }
}

#[derive(Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PinGroupSnapshot {
    pub(crate) current_id: u32,
    pub(crate) groups: Vec<PinGroupSummary>,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
pub(crate) struct PinGroupSummary {
    pub(crate) id: u32,
    pub(crate) title: String,
}

#[derive(Deserialize)]
#[serde(tag = "action", rename_all = "camelCase", deny_unknown_fields)]
pub enum PinGroupRequest {
    List {},
    Create { title: String },
    Switch { id: u32 },
}

#[tauri::command]
pub async fn pin_groups(
    window: WebviewWindow,
    request: PinGroupRequest,
) -> Result<PinGroupSnapshot, String> {
    if window.label() != "main" {
        return Err("请从 Pinora 主窗口管理贴图分组。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        match request {
            PinGroupRequest::List {} => crate::image_window::read_pin_groups(app),
            PinGroupRequest::Create { title } => crate::image_window::create_pin_group(app, title),
            PinGroupRequest::Switch { id } => crate::image_window::switch_pin_group(app, id),
        }
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{from_value, json, to_value};

    #[test]
    fn creates_sequential_groups_without_switching() {
        let mut groups = PinGroups::default();
        assert_eq!(
            to_value(groups.snapshot()).unwrap(),
            json!({ "currentId": 0, "groups": [{ "id": 0, "title": "默认分组" }] }),
        );
        assert_eq!(groups.create("  设计评审  ".into()).unwrap().current_id, 0);
        groups.select(1).unwrap();
        assert_eq!(groups.current_id(), 1);
        assert_eq!(
            to_value(groups.create("Bug triage".into()).unwrap()).unwrap(),
            json!({ "currentId": 1, "groups": [
                { "id": 0, "title": "默认分组" },
                { "id": 1, "title": "设计评审" },
                { "id": 2, "title": "Bug triage" },
            ] }),
        );
        assert!(groups.contains(2));
        assert!(!groups.contains(u32::MAX));
        assert!(groups.select(u32::MAX).is_err());
        assert_eq!(groups.current_id(), 1);
    }

    #[test]
    fn validates_trimmed_titles_in_utf16_and_bounds_the_total_group_count() {
        let mut groups = PinGroups::default();
        for title in [" ", "默认分组 ", "name\0", "\tname", "line\nchange"] {
            assert!(groups.create(title.into()).is_err());
        }
        assert!(groups.create("🙂".repeat(21)).is_err());
        assert_eq!(groups.snapshot().groups.len(), 1);
        groups.create(format!(" {} ", "🙂".repeat(20))).unwrap();
        for id in 2..MAX_GROUPS {
            groups.create(format!("分组 {id}")).unwrap();
        }
        let full = groups.snapshot();
        assert_eq!(full.groups.len(), 32);
        assert!(groups.create("更多分组".into()).is_err());
        assert_eq!(groups.snapshot(), full);
    }

    #[test]
    fn requests_accept_only_the_named_actions_and_their_fields() {
        assert!(matches!(
            from_value(json!({"action": "list"})).unwrap(),
            PinGroupRequest::List {}
        ));
        assert!(
            matches!(from_value(json!({"action": "create", "title": "参考"})).unwrap(), PinGroupRequest::Create { title } if title == "参考")
        );
        assert!(matches!(
            from_value(json!({"action": "switch", "id": 0})).unwrap(),
            PinGroupRequest::Switch { id: 0 }
        ));
        for invalid in [
            json!({"action": "delete", "id": 0}),
            json!({"action": "list", "title": "多余"}),
            json!({"action": "create", "id": 2, "title": "参考"}),
            json!({"action": "switch", "id": -1}),
            json!({"action": "switch", "id": "2"}),
        ] {
            assert!(from_value::<PinGroupRequest>(invalid).is_err());
        }
    }
}
