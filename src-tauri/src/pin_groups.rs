use serde::{Deserialize, Serialize};
use tauri::{Manager, WebviewWindow};

const MAX_GROUPS: usize = 32;
const MAX_TITLE_UNITS: usize = 40;
const DEFAULT_GROUP_ID: u32 = 0;

pub(crate) struct PinGroups {
    current_id: u32,
    next_id: u32,
    groups: Vec<PinGroupSummary>,
}

impl Default for PinGroups {
    fn default() -> Self {
        Self {
            current_id: DEFAULT_GROUP_ID,
            next_id: DEFAULT_GROUP_ID + 1,
            groups: vec![PinGroupSummary {
                id: DEFAULT_GROUP_ID,
                title: "默认分组".into(),
            }],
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
            groups: self.groups.clone(),
        }
    }

    pub(crate) fn create(&mut self, title: String) -> Result<PinGroupSnapshot, String> {
        let title = self.validate_title(&title, None)?;
        if self.groups.len() >= MAX_GROUPS {
            return Err("最多可创建 32 个贴图分组（含默认分组）。".into());
        }
        let id = self.next_id;
        self.next_id = id.checked_add(1).ok_or("贴图分组编号已用尽。")?;
        self.groups.push(PinGroupSummary { id, title });
        Ok(self.snapshot())
    }

    pub(crate) fn rename(&mut self, id: u32, title: String) -> Result<PinGroupSnapshot, String> {
        let index = self.index_of(id).ok_or("找不到该贴图分组。")?;
        self.groups[index].title = self.validate_title(&title, Some(id))?;
        Ok(self.snapshot())
    }

    pub(crate) fn reorder(&mut self, ids: Vec<u32>) -> Result<PinGroupSnapshot, String> {
        const INVALID_ORDER: &str = "排序必须包含每个现有贴图分组，且每组只出现一次。";
        if ids.len() != self.groups.len() {
            return Err(INVALID_ORDER.into());
        }
        let mut ordered: Vec<PinGroupSummary> = Vec::with_capacity(ids.len());
        for id in ids {
            let index = self.index_of(id).ok_or(INVALID_ORDER)?;
            if ordered.iter().any(|group| group.id == id) {
                return Err(INVALID_ORDER.into());
            }
            ordered.push(self.groups[index].clone());
        }
        self.groups = ordered;
        Ok(self.snapshot())
    }

    pub(crate) fn delete(&mut self, id: u32) -> Result<PinGroupSnapshot, String> {
        if id == DEFAULT_GROUP_ID || id == self.current_id {
            return Err("默认分组和当前分组不能删除。".into());
        }
        let index = self.index_of(id).ok_or("找不到该贴图分组。")?;
        self.groups.remove(index);
        Ok(self.snapshot())
    }

    fn validate_title(&self, title: &str, renamed_id: Option<u32>) -> Result<String, String> {
        let trimmed = title.trim();
        if trimmed.is_empty()
            || trimmed.encode_utf16().take(MAX_TITLE_UNITS + 1).count() > MAX_TITLE_UNITS
            || title.chars().any(char::is_control)
        {
            return Err("分组名称须为 1 到 40 个 UTF-16 代码单元，且不能包含控制字符。".into());
        }
        if self
            .groups
            .iter()
            .any(|group| Some(group.id) != renamed_id && group.title == trimmed)
        {
            return Err("已存在同名的贴图分组。".into());
        }
        Ok(trimmed.to_owned())
    }

    fn index_of(&self, id: u32) -> Option<usize> {
        self.groups.iter().position(|group| group.id == id)
    }

    pub(crate) fn contains(&self, id: u32) -> bool {
        self.index_of(id).is_some()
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

#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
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
    Rename { id: u32, title: String },
    Reorder { ids: Vec<u32> },
    Delete { id: u32 },
}

#[derive(Deserialize)]
#[serde(tag = "action", rename_all = "camelCase", deny_unknown_fields)]
pub enum PinGroupMembershipRequest {
    List {},
    Move { id: u32 },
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
        let changes_groups = !matches!(&request, PinGroupRequest::List {});
        let result = match request {
            PinGroupRequest::List {} => crate::image_window::read_pin_groups(app),
            PinGroupRequest::Create { title } => crate::image_window::create_pin_group(app, title),
            PinGroupRequest::Switch { id } => crate::image_window::switch_pin_group(app, id),
            PinGroupRequest::Rename { id, title } => {
                crate::image_window::rename_pin_group(app, id, title)
            }
            PinGroupRequest::Reorder { ids } => crate::image_window::reorder_pin_groups(app, ids),
            PinGroupRequest::Delete { id } => crate::image_window::delete_pin_group(app, id),
        };
        if changes_groups && result.is_ok() {
            crate::lifecycle::refresh_tray_pin_groups(app);
        }
        result
    })
    .await
    .map_err(|error| error.to_string())?
}

fn require_pin_group_caller(label: &str) -> Result<(), &'static str> {
    if label.starts_with("pin-") {
        Ok(())
    } else {
        Err("请从贴图窗口选择分组。")
    }
}

#[tauri::command]
pub async fn pin_group_membership(
    window: WebviewWindow,
    request: PinGroupMembershipRequest,
) -> Result<PinGroupSnapshot, String> {
    require_pin_group_caller(window.label())?;
    tauri::async_runtime::spawn_blocking(move || match request {
        PinGroupMembershipRequest::List {} => {
            crate::image_window::list_pin_group_membership(&window)
        }
        PinGroupMembershipRequest::Move { id } => {
            crate::image_window::move_pin_to_group(&window, id)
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
    fn metadata_edits_keep_selection_and_never_reuse_removed_ids() {
        let mut groups = PinGroups::default();
        groups.create("计划".into()).unwrap();
        groups.create("参考".into()).unwrap();
        groups.select(2).unwrap();

        groups.rename(0, "  主分组  ".into()).unwrap();
        groups.rename(2, "  参考  ".into()).unwrap();
        groups.rename(2, "  图像参考  ".into()).unwrap();
        let reordered = groups.reorder(vec![2, 0, 1]).unwrap();
        assert_eq!(
            to_value(reordered).unwrap(),
            json!({ "currentId": 2, "groups": [
                { "id": 2, "title": "图像参考" },
                { "id": 0, "title": "主分组" },
                { "id": 1, "title": "计划" },
            ] }),
        );

        groups.delete(1).unwrap();
        assert!(!groups.contains(1));
        assert!(groups.select(1).is_err());
        let created = groups.create("计划".into()).unwrap();
        assert_eq!(
            to_value(created).unwrap(),
            json!({ "currentId": 2, "groups": [
                { "id": 2, "title": "图像参考" },
                { "id": 0, "title": "主分组" },
                { "id": 3, "title": "计划" },
            ] }),
        );
    }

    #[test]
    fn invalid_metadata_edits_leave_the_complete_snapshot_unchanged() {
        let mut groups = PinGroups::default();
        groups.create("计划".into()).unwrap();
        groups.create("参考".into()).unwrap();
        groups.select(2).unwrap();
        let saved = groups.snapshot();

        for invalid_order in [
            vec![],
            vec![0, 2],
            vec![0, 0, 2],
            vec![0, 3, 2],
            vec![0, 1, 2, 3],
        ] {
            assert!(groups.reorder(invalid_order).is_err());
            assert_eq!(groups.snapshot(), saved);
        }
        for (id, invalid_title) in [
            (1, " 默认分组 ".into()),
            (1, "\t计划".into()),
            (1, "🙂".repeat(21)),
            (3, "未知".into()),
        ] {
            assert!(groups.rename(id, invalid_title).is_err());
            assert_eq!(groups.snapshot(), saved);
        }
        for protected_or_unknown in [0, 2, 3] {
            assert!(groups.delete(protected_or_unknown).is_err());
            assert_eq!(groups.snapshot(), saved);
        }
        groups.next_id = u32::MAX;
        assert!(groups.create("编号已用尽".into()).is_err());
        assert_eq!(groups.snapshot(), saved);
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
        assert!(matches!(
            from_value(json!({"action": "rename", "id": 2, "title": "样本"})).unwrap(),
            PinGroupRequest::Rename { id: 2, title } if title == "样本"
        ));
        assert!(matches!(
            from_value(json!({"action": "reorder", "ids": [2, 0, 1]})).unwrap(),
            PinGroupRequest::Reorder { ids } if ids == [2, 0, 1]
        ));
        assert!(matches!(
            from_value(json!({"action": "delete", "id": 1})).unwrap(),
            PinGroupRequest::Delete { id: 1 }
        ));
        for invalid in [
            json!({"action": "merge", "id": 0}),
            json!({"action": "list", "title": "多余"}),
            json!({"action": "create", "id": 2, "title": "参考"}),
            json!({"action": "switch", "id": -1}),
            json!({"action": "switch", "id": "2"}),
            json!({"action": "rename", "id": 1}),
            json!({"action": "reorder", "ids": [0, "2"]}),
            json!({"action": "delete", "id": 1, "force": true}),
        ] {
            assert!(from_value::<PinGroupRequest>(invalid).is_err());
        }
    }

    #[test]
    fn membership_requests_only_list_or_move_the_implicit_caller() {
        assert!(matches!(
            from_value(json!({"action": "list"})).unwrap(),
            PinGroupMembershipRequest::List {}
        ));
        assert!(matches!(
            from_value(json!({"action": "move", "id": 0})).unwrap(),
            PinGroupMembershipRequest::Move { id: 0 }
        ));
        for invalid in [
            json!({"action": "list", "id": 1}),
            json!({"action": "move"}),
            json!({"action": "move", "id": 1, "pinId": "pin-2"}),
            json!({"action": "move", "id": 1, "groupId": 2}),
            json!({"action": "move", "id": "1"}),
            json!({"action": "move", "id": -1}),
            json!({"action": "create", "title": "更多"}),
            json!({"action": "switch", "id": 1}),
            json!({"action": "delete", "id": 1}),
        ] {
            assert!(from_value::<PinGroupMembershipRequest>(invalid).is_err());
        }
        assert!(from_value::<PinGroupRequest>(json!({"action": "move", "id": 1})).is_err());
    }

    #[test]
    fn membership_access_is_scoped_to_pin_windows() {
        assert!(require_pin_group_caller("pin-1").is_ok());
        for label in ["main", "editor", "selection-1", "ocr-pin-1"] {
            assert!(require_pin_group_caller(label).is_err());
        }
        let pin_only: serde_json::Value =
            serde_json::from_str(include_str!("../capabilities/pin-transforms.json")).unwrap();
        assert_eq!(pin_only["windows"], json!(["pin-*"]));
        assert!(pin_only["permissions"]
            .as_array()
            .unwrap()
            .contains(&json!("allow-pin-group-membership")));
        for other in [
            include_str!("../capabilities/main.json"),
            include_str!("../capabilities/images.json"),
        ] {
            let capability: serde_json::Value = serde_json::from_str(other).unwrap();
            assert!(!capability["permissions"]
                .as_array()
                .unwrap()
                .contains(&json!("allow-pin-group-membership")));
        }
    }
}
