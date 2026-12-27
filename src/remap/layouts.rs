//! 参照フィールドの配置の表と、それに沿った書き換え。
//! 製品の書き換えはゲームの参照記録に従うため、ここは実セーブで配置を確かめるテストだけが使う。

use super::*;

impl EntityRemap {
    /// 同じアーキタイプ内でも、選別された個体だけを削除できるようにする。
    pub fn from_removed_ids(total: u32, removed: &[u32]) -> Result<Self, String> {
        let mut cursor = 0;
        let mut segments = Vec::new();
        for &id in removed {
            if id < cursor || id >= total {
                return Err("削除対象IDが昇順でないか、保存IDの範囲外です".into());
            }
            segments.push((id - cursor, false));
            segments.push((1, true));
            cursor = id + 1;
        }
        segments.push((total - cursor, false));
        Self::from_archetypes(segments)
    }

    /// 型定義で確認した参照フィールドだけを変更する。
    /// 参照が途中で不正と分かっても、呼び出し元のデータには書き込まない。
    pub fn rewrite(&self, payload: &[u8], layout: ReferenceLayout) -> Result<Vec<u8>, String> {
        if let ReferenceLayout::ComponentBuffer { entities, element } = layout {
            return self.rewrite_component_buffer(payload, entities, element);
        }
        if matches!(
            layout,
            ReferenceLayout::CityStatisticsEvents | ReferenceLayout::LegacyCityStatisticsEntities
        ) {
            return self.rewrite_statistics(payload, layout);
        }
        if matches!(layout, ReferenceLayout::ChirpLinkSystem) {
            return self.rewrite_chirps(payload);
        }
        if matches!(
            layout,
            ReferenceLayout::ClimateSystem | ReferenceLayout::LegacyCityConfigurationSystem
        ) {
            return self.rewrite_configuration(payload, layout);
        }
        let (start, stride, count) = layout.records(payload)?;
        let mut output = payload.to_vec();
        for index in 0..count {
            self.rewrite_id(&mut output[start + index * stride..][..4], false)?;
        }
        Ok(output)
    }

    fn rewrite_component_buffer(
        &self,
        payload: &[u8],
        entities: usize,
        element: ReferenceBufferElement,
    ) -> Result<Vec<u8>, String> {
        let mut output = payload.to_vec();
        let mut rest = output.as_mut_slice();
        for _ in 0..entities {
            let count = read_count(take(&mut rest, 4)?)?;
            for _ in 0..count {
                if matches!(element, ReferenceBufferElement::StorageTransferRequest) {
                    take(&mut rest, 6)?; // 資源区分と数量
                }
                self.rewrite_id(take(&mut rest, 4)?, false)?;
                match element {
                    ReferenceBufferElement::Entity
                    | ReferenceBufferElement::StorageTransferRequest => {}
                    ReferenceBufferElement::NavigationLane => {
                        take(&mut rest, 12)?; // 曲線座標2つとフラグ
                    }
                    ReferenceBufferElement::BlockedLane => {
                        take(&mut rest, 8)?; // 曲線座標2つ
                    }
                    ReferenceBufferElement::Queue => {
                        take(&mut rest, 2)?; // 有効期限
                        let radius = f32::from_le_bytes(take(&mut rest, 4)?.try_into().unwrap());
                        if radius > 0.0 {
                            take(&mut rest, 12)?; // 球の中心座標
                        }
                    }
                    ReferenceBufferElement::Path => {
                        let packed = take(&mut rest, 1)?[0];
                        for part in [packed & 15, packed >> 4] {
                            match part {
                                0 | 1 => {}
                                2 => {
                                    take(&mut rest, 4)?;
                                } // 0・1以外の曲線座標
                                _ => return Err("経路の座標表現が不正です".into()),
                            }
                        }
                        take(&mut rest, 1)?; // PathElementFlags
                    }
                    ReferenceBufferElement::Policy => {
                        take(&mut rest, 5)?;
                    }
                    ReferenceBufferElement::EntityWithValue => {
                        take(&mut rest, 4)?;
                    }
                    ReferenceBufferElement::Employee => {
                        take(&mut rest, 1)?;
                    }
                    ReferenceBufferElement::LegacyServiceBudget => {
                        take(&mut rest, 8)?;
                    }
                    ReferenceBufferElement::LegacyTrip => {
                        take(&mut rest, 6)?;
                    }
                    ReferenceBufferElement::EntityPair
                    | ReferenceBufferElement::PathInformation => {
                        self.rewrite_id(take(&mut rest, 4)?, false)?;
                        if matches!(element, ReferenceBufferElement::PathInformation) {
                            take(&mut rest, 16)?; // 距離・所要時間・費用・経路フラグ
                        }
                    }
                }
            }
        }
        require_consumed(rest)?;
        Ok(output)
    }

    fn rewrite_statistics(
        &self,
        payload: &[u8],
        layout: ReferenceLayout,
    ) -> Result<Vec<u8>, String> {
        check_system_length(payload)?;
        let mut output = payload.to_vec();
        let mut rest = &mut output[4..];
        if matches!(layout, ReferenceLayout::CityStatisticsEvents) {
            // 繁華街では件数、直近のサンプルフレーム、イベント配列が並ぶ。
            take(&mut rest, 8)?;
            let count = read_count(take(&mut rest, 4)?)?;
            // StatisticsEvent は統計の種類・分類値・変化量の3つ。保存IDは持たない。
            take_records(&mut rest, count, 12)?;
        } else {
            // statisticsRefactor より古い分岐だけにある統計用エンティティ。
            for _ in 0..3 {
                self.rewrite_id(take(&mut rest, 4)?, false)?;
            }
            let count = read_count(take(&mut rest, 4)?)?;
            take_records(&mut rest, count, 8)?;
            let count = read_count(take(&mut rest, 4)?)?;
            for field in take_records(&mut rest, count, 4)?.as_chunks_mut::<4>().0 {
                self.rewrite_id(field, false)?;
            }
            take(&mut rest, 8)?;
        }
        require_consumed(rest)?;
        Ok(output)
    }

    fn rewrite_configuration(
        &self,
        payload: &[u8],
        layout: ReferenceLayout,
    ) -> Result<Vec<u8>, String> {
        check_system_length(payload)?;
        let mut output = payload.to_vec();
        let mut rest = &mut output[4..];
        if matches!(layout, ReferenceLayout::ClimateSystem) {
            self.rewrite_id(take(&mut rest, 4)?, false)?;
            for _ in 0..2 {
                let count = read_count(take(&mut rest, 4)?)?;
                for _ in 0..count {
                    self.rewrite_id(take(&mut rest, 4)?, false)?;
                }
            }
            take(&mut rest, 4)?; // 気温の基準高度
        } else {
            // 繁華街の形式。必要コンテンツ一覧と保存Mod一覧が追加される前のレイアウト。
            skip_string(&mut rest)?;
            self.rewrite_id(take(&mut rest, 4)?, false)?; // テーマ
            take(&mut rest, 26)?; // 左側通行・災害とカメラの座標・向き・ズーム
            self.rewrite_id(take(&mut rest, 4)?, false)?; // カメラの追跡対象
            take(&mut rest, 2)?; // 資金・解放オプション
        }
        if !rest.is_empty() {
            return Err("システムブロックの末尾に未解釈のデータがあります".into());
        }
        Ok(output)
    }
}

fn take_records<'a>(
    rest: &mut &'a mut [u8],
    count: usize,
    stride: usize,
) -> Result<&'a mut [u8], String> {
    let size = count
        .checked_mul(stride)
        .ok_or("レコードの長さが範囲外です")?;
    take(rest, size)
}

fn require_consumed(rest: &[u8]) -> Result<(), String> {
    if rest.is_empty() {
        Ok(())
    } else {
        Err("参照ブロックの末尾に未解釈のデータがあります".into())
    }
}

/// 「繁華街」のバッファと、インストール済みゲームのシリアライザーの両方で確認した配置。
pub enum ReferenceLayout {
    CurrentVehicle {
        entities: usize,
    },
    CurrentTransport {
        entities: usize,
    },
    CurrentBuilding {
        entities: usize,
    },
    HouseholdMember {
        entities: usize,
    },
    Owner {
        entities: usize,
    },
    LegacyTransport {
        entities: usize,
    },
    CitySystem,
    TriggerSystem,
    ChirpLinkSystem,
    MarkerIconSystem,
    ElectricityFlowSystem,
    WaterPipeFlowSystem,
    MapTileSystem,
    RoutePathSystem,
    ClimateSystem,
    LegacyCityConfigurationSystem,
    CityStatisticsEvents,
    LegacyCityStatisticsEntities,
    ComponentBuffer {
        entities: usize,
        element: ReferenceBufferElement,
    },
}

/// 要素数に続く参照と付随データの配置を、ゲームのシリアライザーと照合したもの。
pub enum ReferenceBufferElement {
    Entity,
    EntityPair,
    EntityWithValue,
    NavigationLane,
    BlockedLane,
    Queue,
    Path,
    PathInformation,
    Policy,
    Employee,
    LegacyServiceBudget,
    LegacyTrip,
    StorageTransferRequest,
}

impl ReferenceBufferElement {
    /// 繁華街で使用される旧形式。型IDはファイル内の型名から引く。
    pub fn for_beartris(name: &str) -> Option<Self> {
        Some(match name {
            "Game.Vehicles.CarNavigationLane"
            | "Game.Vehicles.WatercraftNavigationLane"
            | "Game.Vehicles.TrainNavigationLane"
            | "Game.Vehicles.AircraftNavigationLane" => Self::NavigationLane,
            "Game.Vehicles.LayoutElement"
            | "Game.Triggers.ChirpEntity"
            | "Game.Triggers.ChirpLink"
            | "Game.Triggers.LifePathEntry"
            | "Game.Routes.DispatchedRequest"
            | "Game.Net.AggregateElement"
            | "Game.Events.TargetElement"
            | "Game.Buildings.Patient"
            | "Game.Buildings.Occupant"
            | "Game.Simulation.ServiceDispatch"
            | "Game.Areas.ServiceDistrict"
            | "Game.Areas.WoodResource"
            | "Game.Citizens.CoordinatedMeetingAttendee" => Self::Entity,
            "Game.Citizens.PetTrip" => Self::EntityPair,
            "Game.Net.ConnectedNode" | "Game.Citizens.LookingForPartner" => Self::EntityWithValue,
            "Game.Pathfind.PathElement" => Self::Path,
            "Game.Pathfind.PathInformations" => Self::PathInformation,
            "Game.Objects.BlockedLane" => Self::BlockedLane,
            "Game.Creatures.Queue" => Self::Queue,
            "Game.Policies.Policy" => Self::Policy,
            "Game.Companies.Employee" => Self::Employee,
            "Game.Companies.StorageTransferRequest" => Self::StorageTransferRequest,
            "Game.Simulation.ServiceBudgetData" => Self::LegacyServiceBudget,
            "Game.Citizens.TripNeeded" => Self::LegacyTrip,
            _ => return None,
        })
    }
}

impl ReferenceLayout {
    fn records(self, payload: &[u8]) -> Result<(usize, usize, usize), String> {
        let (start, stride, count) = match self {
            Self::CurrentVehicle { entities } => (0, 8, entities),
            Self::LegacyTransport { entities } => (0, 20, entities),
            Self::CurrentTransport { entities }
            | Self::CurrentBuilding { entities }
            | Self::HouseholdMember { entities }
            | Self::Owner { entities } => (0, 4, entities),
            Self::CitySystem => {
                check_system_length(payload)?;
                (4, 4, 1)
            }
            Self::TriggerSystem | Self::MapTileSystem | Self::RoutePathSystem => {
                check_system_length(payload)?;
                let count = read_count(payload.get(4..).unwrap_or_default())?;
                let stride = if matches!(self, Self::TriggerSystem) {
                    8
                } else {
                    4
                };
                (8, stride, count)
            }
            Self::MarkerIconSystem => (4, 4, 2),
            Self::ElectricityFlowSystem => return Self::utility_records(payload, 16),
            Self::WaterPipeFlowSystem => return Self::utility_records(payload, 20),
            Self::ChirpLinkSystem
            | Self::ClimateSystem
            | Self::LegacyCityConfigurationSystem
            | Self::CityStatisticsEvents
            | Self::LegacyCityStatisticsEntities
            | Self::ComponentBuffer { .. } => {
                unreachable!("可変長レコードは専用の処理で書き換える")
            }
        };
        let size = count
            .checked_mul(stride)
            .and_then(|bytes| bytes.checked_add(start));
        if size != Some(payload.len()) {
            return Err("参照レコードの件数とバイト数が一致しません".into());
        }
        if matches!(self, Self::MarkerIconSystem) {
            check_system_length(payload)?;
        }
        Ok((start, stride, count))
    }

    fn utility_records(
        payload: &[u8],
        expected_size: usize,
    ) -> Result<(usize, usize, usize), String> {
        check_system_length(payload)?;
        if payload.len() != expected_size {
            return Err("公共設備システムのバージョンに対応していません".into());
        }
        Ok((4, 4, 2))
    }
}
